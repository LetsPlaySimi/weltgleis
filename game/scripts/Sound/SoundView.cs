using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Weltgleis.Core.Looks;
using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;
using Weltgleis.Core.Sound;
using Weltgleis.Game.Touch;
using Weltgleis.Game.Trains;

namespace Weltgleis.Game.Sound;

/// <summary>
/// The loudspeakers of a drive. <see cref="TrainSound"/> makes the samples in the background and a little ahead, so that the sound goes on
/// when a frame takes long. This only says how the train runs and keeps every loudspeaker at its bogie.
/// </summary>
internal sealed partial class SoundView : Node3D
{
    private const float Ahead = 0.1f;            // s that are ready before they are heard
    private const float HalfLoudAt = 15;         // m, where a sound has the loudness of its file
    private const float BogieHeight = 0.5f, MotorHeight = 1.5f, HornHeight = 3.5f;
    private const float CabChange = 0.25f, TunnelChange = 0.6f;     // s
    private const float SurroundingsInCab = -14; // dB

    private readonly TrainSimulation _train;
    private readonly RouteLine _route;
    private readonly IReadOnlyList<Carriage> _carriages;
    private readonly SoundFiles _files;
    private readonly Func<IEnumerable<double>> _joints;
    private readonly List<(SoundEmitter Emitter, Node3D? Place, AudioStreamGeneratorPlayback Playback)> _speakers = [];
    private readonly bool _isMovie = OS.HasFeature("movie");
    private Task<TrainSound>? _loading;
    private TrainSound? _sound;
    private AudioStreamPlayer? _around;
    private Task? _feeding;
    private volatile bool _ends;
    private Vector2[] _frames = [];
    private double _movieTime;
    private float _inCab, _inTunnel;
    private int _rate, _space;
    private double _made, _worked; // s of sound, and how long they took
    private int _early;            // gaps of the first second, before everything runs

    /// <param name="joints">Places on the route with joints in the rails.</param>
    public SoundView(TrainSimulation train, RouteLine route, IReadOnlyList<Carriage> carriages, SoundFiles files, Func<IEnumerable<double>> joints)
    {
        (_train, _route, _carriages, _files, _joints) = (train, route, carriages, files, joints);
        Name = "Sound";
    }

    /// <summary>Whether there is sound at all in this start of the game.</summary>
    public static bool IsOn => !OS.GetCmdlineUserArgs().Contains("--no-sound");

    public override void _Ready()
    {
        _rate = (int)AudioServer.GetMixRate();
        var near = TouchMode.IsTablet ? 4 : 8;
        _loading = Background.Run(() =>
        {
            _files.Keep(_carriages.Select(c => c.Vehicle));
            var vehicles = _train.Vehicles.Select((v, i) => new SoundingVehicle(v, _carriages[i].Vehicle.Info.Kind.ToString().ToLowerInvariant(), _files.Of(_carriages[i].Vehicle))).ToArray();
            return new TrainSound(_files.General(), vehicles, _rate, System.Environment.TickCount & 0xFFFF, near);
        });
        _route.Changed += FindKnocks;
    }

    private void FindKnocks() => _sound?.SetKnocks(TrackKnocks.Along(_route, _joints()));

    /// <summary>Puts up the loudspeakers as soon as everything has been read.</summary>
    private void Start(TrainSound sound)
    {
        _sound = sound;
        FindKnocks();
        foreach (var emitter in sound.Emitters)
        {
            var stream = new AudioStreamGenerator { MixRate = _rate, BufferLength = 2 * Ahead };
            if (emitter.Place is SoundPlace.Cab or SoundPlace.Surroundings or SoundPlace.Warnings)
            {
                var player = new AudioStreamPlayer { Stream = stream, Bus = emitter.Place switch { SoundPlace.Cab => Volumes.Inside, SoundPlace.Warnings => Volumes.Interface, _ => Volumes.Surroundings } };
                AddChild(player);
                if (emitter.Place == SoundPlace.Surroundings) _around = player;
                player.Play();
                _speakers.Add((emitter, null, (AudioStreamGeneratorPlayback)player.GetStreamPlayback()));
            }
            else
            {
                // No Doppler effect from the engine: it would hear a jump whenever the world is moved back to its origin.
                var player = new AudioStreamPlayer3D
                {
                    Stream = stream,
                    Bus = Volumes.Outside,
                    UnitSize = HalfLoudAt,
                    MaxDb = 3,
                    AttenuationFilterCutoffHz = 6000,
                    AttenuationFilterDb = -12,
                    PanningStrength = 0.7f,
                };
                AddChild(player);
                player.Play();
                _speakers.Add((emitter, player, (AudioStreamGeneratorPlayback)player.GetStreamPlayback()));
            }
        }
        _space = _speakers.Min(s => s.Playback.GetFramesAvailable());
        _frames = new Vector2[TrainSound.MostFrames];
        Place();
        // A film is made frame by frame, however long each of them takes. The sound has to keep in step.
        if (!_isMovie) _feeding = Background.Run(Feed);
    }

    private static double Clock => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    /// <summary>Tells how the train runs. Once in every frame, after the camera has moved.</summary>
    /// <param name="lead">The body of the first vehicle.</param>
    /// <param name="rides">Whether the camera moves with the train.</param>
    public void Update(double delta, Node3D lead, bool rides, bool inCab, bool paused)
    {
        _movieTime += delta;
        if (_sound is null)
        {
            if (_loading is null || _isMovie && !_loading.IsCompleted && !Wait(_loading) || !_loading.IsCompleted) return;
            if (!_loading.IsCompletedSuccessfully)
            {
                if (_loading.IsFaulted) GD.PushWarning($"There is no sound: {_loading.Exception!.InnerException}");
                _loading = null;
                return;
            }
            Start(_loading.Result);
        }

        inCab &= rides;
        var eye = GetViewport().GetCamera3D()?.GlobalPosition ?? lead.GlobalPosition;
        var away = eye - lead.GlobalPosition;
        var ahead = away.Dot(-lead.GlobalBasis.Z.Normalized());
        var behind = _train.Leader.Offset - ahead;
        var daylight = Graphics.Current.Sky == SkyPicture.Evening ? 0.5 : 1;
        var listener = new Listener(behind, Math.Sqrt(Math.Max(0, away.LengthSquared() - ahead * ahead)), rides, inCab);
        _sound!.Observe(_train, _route, listener, daylight, paused || ViewTour.IsStill, _isMovie ? _movieTime : Clock);
        Place();

        var step = (float)Math.Min(delta, 0.1);
        _inCab = Mathf.MoveToward(_inCab, inCab ? 1 : 0, step / CabChange);
        _inTunnel = Mathf.MoveToward(_inTunnel, _route.WayAt(_train.Position - behind).Way.Tunnel ? 1 : 0, step / TunnelChange);
        Volumes.Hear(_inCab, _inTunnel);
        if (_around is not null && _around.VolumeDb != SurroundingsInCab * _inCab) _around.VolumeDb = SurroundingsInCab * _inCab;
        if (_isMovie) Fill();
    }

    private static bool Wait(Task task)
    {
        ((IAsyncResult)task).AsyncWaitHandle.WaitOne();
        return true;
    }

    private void Place()
    {
        foreach (var (emitter, place, _) in _speakers)
        {
            if (place is null) continue;
            var pose = _route.PoseAt(_train.Position - emitter.Behind);
            place.Position = Draw.ToTransform(pose).Origin + new Vector3(0, emitter.Place switch { SoundPlace.Front => HornHeight, SoundPlace.Vehicle => MotorHeight, _ => BogieHeight }, 0);
        }
    }

    /// <summary>Keeps the loudspeakers supplied until the drive is over.</summary>
    private void Feed()
    {
        while (!_ends && !Background.Ending.IsCancellationRequested)
        {
            Fill();
            Thread.Sleep(4);
        }
    }

    private void Fill()
    {
        // All of them are emptied at the same pace, but not at the same moment.
        var (most, least) = (0, int.MaxValue);
        foreach (var (_, _, playback) in _speakers)
        {
            var available = playback.GetFramesAvailable();
            (most, least) = (Math.Max(most, available), Math.Min(least, available));
        }
        var ready = _space - most;
        var wanted = Math.Min(Math.Min((int)(Ahead * _rate) - ready, least), TrainSound.MostFrames);
        if (wanted < 128) return;
        var begin = Stopwatch.GetTimestamp();
        _sound!.Render(wanted, (_isMovie ? _movieTime : Clock) + (double)ready / _rate);
        foreach (var (emitter, _, playback) in _speakers)
        {
            var (left, right) = (emitter.Left, emitter.Right.Length > 0 ? emitter.Right : emitter.Left);
            for (var i = 0; i < wanted; i++) _frames[i] = new Vector2(left[i], right[i]);
            playback.PushBuffer(_frames.AsSpan(0, wanted));
        }
        if (_made < 1) _early = Gaps();
        _made += (double)wanted / _rate;
        _worked += Stopwatch.GetElapsedTime(begin).TotalSeconds;
    }

    private int Gaps() => _speakers.Sum(s => s.Playback.GetSkips());

    public override void _ExitTree()
    {
        _route.Changed -= FindKnocks;
        _ends = true;
        // The loudspeakers go away with this node, so nobody may push into them any more.
        _feeding?.Wait();
        if (Main.Option("--program") is not null && _made > 0)
            GD.Print(FormattableString.Invariant($"Sound: {_speakers.Count} loudspeakers, {_made:0.0} s made in {_worked:0.00} s, {Gaps() - _early} gaps."));
        Volumes.Hear(0, 0);
    }
}

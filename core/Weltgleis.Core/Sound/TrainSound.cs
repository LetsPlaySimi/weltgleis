using Weltgleis.Core.Network;
using Weltgleis.Core.Simulation;

namespace Weltgleis.Core.Sound;

/// <summary>A vehicle and what it has of its own besides the sounds that all have.</summary>
/// <param name="Kind">locomotive, coach or wagon.</param>
public sealed record SoundingVehicle(Vehicle Vehicle, string Kind, SoundSet? Own);

/// <summary>Who hears the train, and from where.</summary>
/// <param name="Behind">Metres behind the front of the train, along it. Less than 0 is ahead.</param>
/// <param name="Aside">Metres away from the train, sideways and upwards.</param>
/// <param name="Rides">Whether the listener moves with the train. Somebody beside the track hears the pitch fall when the train has passed.</param>
/// <param name="InCab">Whether the sounds of the cab are heard.</param>
public readonly record struct Listener(double Behind, double Aside, bool Rides, bool InCab);

/// <summary>A place that sound comes from. Who shows the world puts a loudspeaker there.</summary>
public sealed class SoundEmitter
{
    internal SoundEmitter(SoundPlace place, int most, bool stereo) => (Place, Left, Right) = (place, new float[most], stereo ? new float[most] : []);

    public SoundPlace Place { get; }
    /// <summary>Metres behind the front of the train, for those at vehicles and bogies.</summary>
    public double Behind { get => Volatile.Read(ref _behind); internal set => Volatile.Write(ref _behind, value); }
    /// <summary>What <see cref="TrainSound.Render"/> made last.</summary>
    public float[] Left { get; }
    /// <summary>Empty if it has one channel.</summary>
    public float[] Right { get; }

    private double _behind;
}

/// <summary>
/// Everything a train sounds like. The simulation tells it what happens, another thread asks for samples; both may come as irregularly as
/// they like. The bogies near the listener have an emitter each, all others are summed into one ahead and one behind. Every blow of
/// a wheel is calculated to the sample, so its rhythm does not depend on the frames of the game. While it plays it makes no garbage.
/// </summary>
public sealed class TrainSound
{
    /// <summary>The most samples that can be made at once.</summary>
    public const int MostFrames = 4096;

    private const int Block = 256;              // samples for which everything changes evenly
    private const double SpeedOfSound = 343;    // m/s in air at 20 degrees
    private const double Jump = 25;             // m, more than that is another place and not a delay
    private const double Smoothing = 0.06;      // s, for the values, which change only once in a frame
    private const double CurveSmoothing = 0.7;  // s, because the points of the map are 5 m apart
    private const double RateSmoothing = 0.15;  // s, for how fast a pressure changes
    private const double PauseFade = 0.15, StartFade = 0.8, CabFade = 0.25, HandOver = 0.08, Hush = 0.25; // s
    private const float WarningsOutside = 0.4f; // 8 dB less than in the cab (estimate)
    private const int LooksPerFrame = 6;        // bogies whose piece of track is looked at again in one frame
    private const int MostShots = 16, MostMotors = 4;
    private static readonly int Inputs = Enum.GetValues<SoundInput>().Length;

    private sealed class Bogie(int vehicle, double behind, double[] axles, LayerPlayer[] layers)
    {
        public readonly int Vehicle = vehicle;
        public readonly double Behind = behind;
        public readonly double[] Axles = axles;       // metres behind the front of the train
        public readonly LayerPlayer[] Layers = layers;
    }

    /// <summary>What fills an emitter.</summary>
    private sealed class Voice(SoundEmitter emitter, int rate)
    {
        public readonly SoundEmitter Emitter = emitter;
        public readonly ShotPlayer Shots = new(rate, MostShots);
        public LayerPlayer[] Layers = [];
        public int Bogie;
        public float Gain = 1;    // less while it changes over to another bogie
        public double Silence;    // s until it has done so
        public float Level;       // of the last sample
    }

    private readonly IReadOnlyList<SoundingVehicle> _vehicles;
    private readonly Bogie[] _bogies;
    private readonly Voice[] _near, _far, _motors;
    private readonly Voice _horns, _cab, _around, _warnings;
    private readonly SoundEmitter[] _emitters;
    private readonly (Layer Layer, LayerPlayer Player)[][] _farLayers;
    private readonly LayerPlayer[][] _farPlayers;
    private readonly Scratch _scratch;
    private readonly int _rate;

    // ---- Told by the simulation
    private readonly Lock _lock = new();
    private readonly float[] _told;
    private readonly double[] _pressures, _rises;
    private double _pipe, _venting, _toldAt = double.NaN;
    private (double Position, double Speed, double At, Listener Listener, bool Paused) _news;
    private bool _hasNews;
    private int _look;
    private Knock[] _knocks = [];

    // ---- Of the thread that renders
    private readonly float[] _wanted, _values;
    private double _front = double.NaN;
    private float _master, _inside;
    private int _first;            // the first bogie with an emitter of its own

    /// <param name="general">The sounds that all vehicles have in common.</param>
    /// <param name="rate">Samples per second.</param>
    /// <param name="near">How many bogies have an emitter of their own.</param>
    public TrainSound(SoundSet general, IReadOnlyList<SoundingVehicle> vehicles, int rate, int seed, int near = 8)
    {
        (_vehicles, _rate, _scratch) = (vehicles, rate, new Scratch(rate));
        LayerPlayer[] Make(SoundPlace place, int vehicle, int salt)
        {
            // What a vehicle has of its own takes the place of a general sound with the same name.
            var own = vehicles[vehicle].Own?.Layers ?? [];
            return [.. general.Layers.Where(l => own.All(o => o.Source.Name != l.Source.Name)).Concat(own)
                .Where(l => l.Source.At == place && l.IsFor(vehicles[vehicle])).Select((l, i) => new LayerPlayer(l, rate, seed * 7919 + salt * 101 + i))];
        }

        _bogies = [.. vehicles.SelectMany((v, i) => new[] { -1, 1 }.Select(end =>
        {
            var gear = v.Vehicle.Definition.RunningGear;
            var middle = v.Vehicle.Offset + end * gear.BogieSpacing / 2;
            return new Bogie(i, middle, [middle - gear.AxleSpacing / 2, middle + gear.AxleSpacing / 2], Make(SoundPlace.Bogies, i, 1000 + 2 * i + (end + 1) / 2));
        }))];
        Voice Voice(SoundPlace place, bool stereo = false) => new(new SoundEmitter(place, MostFrames, stereo), rate);

        _near = [.. Enumerable.Range(0, Math.Min(near, _bogies.Length)).Select(_ => Voice(SoundPlace.Bogies))];
        _far = _bogies.Length > near ? [Voice(SoundPlace.Bogies), Voice(SoundPlace.Bogies)] : [];
        _farLayers = [.. _far.Select((_, side) => general.Layers.Where(l => l.Source.At == SoundPlace.Bogies).Select((l, i) => (l, new LayerPlayer(l, rate, seed * 7919 + 900 + 40 * side + i))).ToArray())];
        _farPlayers = [.. _farLayers.Select(f => f.Select(l => l.Player).ToArray())];
        _motors = [.. vehicles.Select((v, i) => (Index: i, Layers: Make(SoundPlace.Vehicle, i, 2000 + i))).Where(v => v.Layers.Length > 0).Take(MostMotors).Select(v =>
        {
            var voice = Voice(SoundPlace.Vehicle);
            (voice.Layers, voice.Bogie, voice.Emitter.Behind) = (v.Layers, 2 * v.Index, vehicles[v.Index].Vehicle.Offset);
            return voice;
        })];
        _horns = Voice(SoundPlace.Front);
        _horns.Layers = Make(SoundPlace.Front, 0, 5000);
        _cab = Voice(SoundPlace.Cab, stereo: true);
        _cab.Layers = Make(SoundPlace.Cab, 0, 3000);
        _around = Voice(SoundPlace.Surroundings, stereo: true);
        _around.Layers = Make(SoundPlace.Surroundings, 0, 4000);
        _warnings = Voice(SoundPlace.Warnings);
        _warnings.Layers = Make(SoundPlace.Warnings, 0, 6000);

        _emitters = [.. _near.Concat(_far).Concat(_motors).Append(_horns).Append(_cab).Append(_warnings).Append(_around).Select(v => v.Emitter)];
        (_told, _wanted, _values) = (new float[_bogies.Length * Inputs], new float[_bogies.Length * Inputs], new float[_bogies.Length * Inputs]);
        (_pressures, _rises) = (new double[vehicles.Count], new double[vehicles.Count]);
        for (var i = 0; i < _near.Length; i++) Place(_near[i], i);
    }

    public IReadOnlyList<SoundEmitter> Emitters => _emitters;
    /// <summary>How many warnings there can be. For tests.</summary>
    internal int Warnings => _warnings.Layers.Length;

    /// <summary>Where the wheels hit something, sorted by distance.</summary>
    public void SetKnocks(Knock[] knocks) => Volatile.Write(ref _knocks, knocks);

    // ---- The simulation

    /// <summary>Tells how the train runs. Once in every frame.</summary>
    /// <param name="daylight">From 0 at night to 1 by day.</param>
    /// <param name="now">In seconds, by the same clock as for <see cref="Render"/>.</param>
    public void Observe(TrainSimulation train, RouteLine line, Listener listener, double daylight, bool paused, double now)
    {
        lock (_lock)
        {
            var isFirst = double.IsNaN(_toldAt);
            var step = isFirst || paused ? 0 : Math.Clamp(now - _toldAt, 0, 0.5);
            _toldAt = now;
            _news = (train.Position, train.Speed, now, listener, paused);
            _hasNews = true;
            var pipe = train.Leader.PipePressure;
            if (step > 0) _venting += (Math.Max(0, (_pipe - pipe) / step) - _venting) * (1 - Math.Exp(-step / RateSmoothing));
            if (step > 0 || isFirst) _pipe = pipe;
            for (var v = 0; v < _vehicles.Count; v++)
            {
                var vehicle = _vehicles[v].Vehicle;
                if (step > 0) _rises[v] += ((vehicle.CylinderPressure - _pressures[v]) / step - _rises[v]) * (1 - Math.Exp(-step / RateSmoothing));
                if (step > 0 || isFirst) _pressures[v] = vehicle.CylinderPressure;
                var drive = vehicle.Definition.Drive;
                var traction = drive is null ? 0 : Math.Abs(vehicle.TractiveForce) / drive.MaxTractiveForce;
                bool Moves(int way) => vehicle.DoorsLeft?.Motion == way || vehicle.DoorsRight?.Motion == way;
                var (opens, closes) = (Moves(1) ? 1 : 0, Moves(-1) ? 1 : 0);
                var electric = drive is { MaxDynamicBrakeForce: > 0 } ? vehicle.DynamicBrakeForce / drive.MaxDynamicBrakeForce : 0;
                for (var b = 2 * v; b < 2 * v + 2; b++)
                {
                    var told = _told.AsSpan(b * Inputs, Inputs);
                    told[(int)SoundInput.Speed] = (float)Math.Abs(train.Speed);
                    told[(int)SoundInput.WheelSpeed] = (float)Math.Abs(vehicle.WheelSpeed);
                    told[(int)SoundInput.Traction] = (float)traction;
                    told[(int)SoundInput.ElectricBrake] = (float)electric;
                    told[(int)SoundInput.Effort] = (float)Math.Max(traction, electric);
                    told[(int)SoundInput.CylinderPressure] = (float)vehicle.CylinderPressure;
                    told[(int)SoundInput.BrakeApplying] = (float)Math.Max(0, _rises[v]);
                    told[(int)SoundInput.BrakeReleasing] = (float)Math.Max(0, -_rises[v]);
                    told[(int)SoundInput.PipeVenting] = v == 0 ? (float)_venting : 0;
                    told[(int)SoundInput.Daylight] = (float)daylight;
                    told[(int)SoundInput.VigilanceTone] = train.Protection?.VigilanceTone == true ? 1 : 0;
                    told[(int)SoundInput.ProtectionHorn] = train.Protection?.Horn == true ? 1 : 0;
                    told[(int)SoundInput.HornLow] = train.HornLowSounds ? 1 : 0;
                    told[(int)SoundInput.HornHigh] = train.HornHighSounds ? 1 : 0;
                    told[(int)SoundInput.MainSwitch] = train.HasMainSwitch && train.Controls.MainSwitch ? 1 : 0;
                    told[(int)SoundInput.Compressor] = (float)vehicle.CompressorSpeed;
                    (told[(int)SoundInput.DoorsOpening], told[(int)SoundInput.DoorsClosing]) = (opens, closes);
                    var wipes = train.Wiper.Phase is > 0 and < 0.5;
                    told[(int)SoundInput.WiperFast] = wipes && train.Controls.Wiper == WiperMode.Fast ? 1 : 0;
                    told[(int)SoundInput.WiperSlow] = wipes && train.Controls.Wiper != WiperMode.Fast ? 1 : 0;
                }
            }
            for (var i = 0; i < Math.Min(LooksPerFrame, _bogies.Length); i++)
            {
                _look = (_look + 1) % _bogies.Length;
                var at = train.Position - _bogies[_look].Behind;
                var (way, _) = line.WayAt(at);
                var told = _told.AsSpan(_look * Inputs, Inputs);
                told[(int)SoundInput.Curvature] = (float)(1 / line.CurveRadiusAt(at));
                told[(int)SoundInput.Bridge] = way.Bridge ? 1 : 0;
                told[(int)SoundInput.Tunnel] = way.Tunnel ? 1 : 0;
            }
        }
    }

    // ---- The samples

    /// <summary>Makes the next samples of all <see cref="Emitters"/>.</summary>
    /// <param name="frames">At most <see cref="MostFrames"/>.</param>
    /// <param name="now">When the first of them is heard, by the clock of <see cref="Observe"/>.</param>
    public void Render(int frames, double now)
    {
        if (frames is < 1 or > MostFrames) throw new ArgumentOutOfRangeException(nameof(frames));
        foreach (var emitter in _emitters)
        {
            Array.Clear(emitter.Left, 0, frames);
            if (emitter.Right.Length > 0) Array.Clear(emitter.Right, 0, frames);
        }
        (double Position, double Speed, double At, Listener Listener, bool Paused) news;
        lock (_lock)
        {
            if (!_hasNews) return;
            news = _news;
            _told.CopyTo(_wanted.AsSpan());
        }
        if (double.IsNaN(_front))
        {
            _front = news.Position;
            _wanted.CopyTo(_values.AsSpan());
            _first = WindowFor(news.Listener);
            for (var i = 0; i < _near.Length; i++) Place(_near[i], BogieOf(i));
            _inside = news.Listener.InCab ? 1 : 0;
        }
        var knocks = Volatile.Read(ref _knocks);
        for (var start = 0; start < frames; start += Block)
            RenderBlock(start, Math.Min(Block, frames - start), now + (double)start / _rate, news, knocks);
    }

    private void RenderBlock(int start, int count, double now, in (double Position, double Speed, double At, Listener Listener, bool Paused) news, Knock[] knocks)
    {
        var step = (double)count / _rate;
        var wasSilent = _master == 0;
        _master = news.Paused ? (float)Math.Max(0, _master - step / PauseFade) : (float)Math.Min(1, _master + step / StartFade);
        if (_master == 0 && wasSilent) return;

        // The frames of the game come unevenly. The sound goes on with the speed of the train and corrects itself slowly.
        var expected = news.Position + (news.Paused ? 0 : news.Speed * Math.Clamp(now - news.At, -0.5, 1));
        var away = expected - _front;
        var most = 0.3 + 0.15 * Math.Abs(news.Speed);
        if (Math.Abs(away) > Jump) _front = expected;
        var before = _front;
        if (!news.Paused && (news.Speed != 0 || Math.Abs(away) is > 0.05 and <= Jump)) _front += (news.Speed + Math.Clamp(away * 2, -most, most)) * step;

        var (quick, slow) = ((float)(1 - Math.Exp(-step / Smoothing)), (float)(1 - Math.Exp(-step / CurveSmoothing)));
        for (var i = 0; i < _values.Length; i++)
            _values[i] += (_wanted[i] - _values[i]) * ((SoundInput)(i % Inputs) switch { SoundInput.Curvature => slow, >= SoundInput.HornLow => 1, _ => quick });

        var listener = news.Listener;
        var window = WindowFor(listener);
        // A little to and fro must not hand the bogies over again and again.
        if (Math.Abs(window - _first) >= 2 || window == 0 || window == _bogies.Length - _near.Length) _first = window;
        for (var i = 0; i < _near.Length; i++)
        {
            var voice = _near[i];
            HandOverTo(voice, BogieOf(i), step);
            if (voice.Gain == 0 && voice.Level == 0) continue;
            var bogie = _bogies[voice.Bogie];
            var left = voice.Emitter.Left.AsSpan(start, count);
            var doppler = DopplerOf(bogie.Behind, listener, news.Speed);
            foreach (var axle in bogie.Axles) Roll(axle, bogie.Layers, ValuesOf(voice.Bogie), 1, doppler, voice.Shots, before, count, knocks);
            Play(voice, bogie.Layers, ValuesOf(voice.Bogie), doppler, left, default);
            Ramp(voice, left, default, voice.Gain);
        }
        for (var side = 0; side < _far.Length; side++) PlayFar(side, start, count, listener, news.Speed, before, knocks);
        foreach (var voice in _motors) PlayFixed(voice, start, count, listener, news.Speed);
        PlayFixed(_horns, start, count, listener, news.Speed);

        _inside = Math.Clamp(_inside + (float)((listener.InCab ? step : -step) / CabFade), 0, 1);
        if (_inside > 0 || _cab.Level > 0)
        {
            var left = _cab.Emitter.Left.AsSpan(start, count);
            var right = _cab.Emitter.Right.AsSpan(start, count);
            // The bogie below the driver is louder than the other one (estimate: 8 dB).
            for (var b = 0; b < 2; b++)
                foreach (var axle in _bogies[b].Axles) Roll(axle, _cab.Layers, ValuesOf(0), b == 0 ? 1 : 0.4f, 1, _cab.Shots, before, count, knocks);
            Play(_cab, _cab.Layers, ValuesOf(0), 1, left, right);
            Ramp(_cab, left, right, MathF.Sin(_inside * MathF.PI / 2));
        }
        else _cab.Shots.Clear();

        var aroundLeft = _around.Emitter.Left.AsSpan(start, count);
        var aroundRight = _around.Emitter.Right.AsSpan(start, count);
        Play(_around, _around.Layers, ValuesOf(0), 1, aroundLeft, aroundRight);
        Ramp(_around, aroundLeft, aroundRight, 1);

        var warning = _warnings.Emitter.Left.AsSpan(start, count);
        Play(_warnings, _warnings.Layers, ValuesOf(0), 1, warning, default);
        Ramp(_warnings, warning, default, float.Lerp(WarningsOutside, 1, _inside));
    }

    private ReadOnlySpan<float> ValuesOf(int bogie) => _values.AsSpan(bogie * Inputs, Inputs);

    private void Play(Voice voice, LayerPlayer[] layers, ReadOnlySpan<float> values, double doppler, Span<float> left, Span<float> right)
    {
        foreach (var layer in layers) layer.Play(values, 1, doppler, voice.Shots, left, right, _scratch);
        voice.Shots.Add(left, right);
    }

    /// <summary>An emitter that always stays at the same place of the train.</summary>
    private void PlayFixed(Voice voice, int start, int count, Listener listener, double speed)
    {
        var left = voice.Emitter.Left.AsSpan(start, count);
        Play(voice, voice.Layers, ValuesOf(voice.Bogie), DopplerOf(voice.Emitter.Behind, listener, speed), left, default);
        Ramp(voice, left, default, 1);
    }

    /// <summary>Brings a block to its loudness, evenly from that of the one before.</summary>
    private void Ramp(Voice voice, Span<float> left, Span<float> right, float gain)
    {
        var to = gain * _master;
        var (from, slope) = (voice.Level, (to - voice.Level) / left.Length);
        for (var i = 0; i < left.Length; i++) left[i] *= from + slope * i;
        for (var i = 0; i < right.Length; i++) right[i] *= from + slope * i;
        voice.Level = to;
    }

    /// <summary>Lets a wheelset hit what it has passed in this block.</summary>
    /// <param name="behind">Metres behind the front of the train.</param>
    /// <param name="before">Where the front was at the beginning of the block.</param>
    private void Roll(double behind, LayerPlayer[] layers, ReadOnlySpan<float> values, float factor, double doppler, ShotPlayer shots, double before, int count, Knock[] knocks)
    {
        var (from, to) = (before - behind, _front - behind);
        if (from == to) return;
        var (low, high) = from < to ? (from, to) : (to, from);
        for (var i = FirstBeyond(knocks, low); i < knocks.Length && knocks[i].Distance <= high; i++)
        {
            var wait = (int)((knocks[i].Distance - from) / (to - from) * (count - 1));
            foreach (var layer in layers) layer.Hit(values, factor, doppler, shots, knocks[i].Kind, wait);
        }
    }

    private static int FirstBeyond(Knock[] knocks, double distance)
    {
        var (low, high) = (0, knocks.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (knocks[middle].Distance > distance) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    // ---- Which bogies are near

    /// <summary>The first of the bogies that have an emitter of their own.</summary>
    private int WindowFor(Listener listener)
    {
        if (_bogies.Length == _near.Length) return 0;
        var nearest = 0;
        for (var i = 1; i < _bogies.Length; i++)
            if (Math.Abs(_bogies[i].Behind - listener.Behind) < Math.Abs(_bogies[nearest].Behind - listener.Behind)) nearest = i;
        return Math.Clamp(nearest - _near.Length / 2, 0, _bogies.Length - _near.Length);
    }

    /// <summary>The bogie of an emitter. When the near ones change, most emitters keep theirs.</summary>
    private int BogieOf(int emitter)
    {
        var count = _near.Length;
        return _first + ((emitter - _first) % count + count) % count;
    }

    private void Place(Voice voice, int bogie) => (voice.Bogie, voice.Emitter.Behind) = (bogie, _bogies[bogie].Behind);

    /// <summary>Changes an emitter over to another bogie. It is silent for a moment, because the loudspeaker moves at another time than the sound.</summary>
    private void HandOverTo(Voice voice, int bogie, double step)
    {
        if (voice.Bogie == bogie && voice.Silence <= 0)
        {
            voice.Gain = (float)Math.Min(1, voice.Gain + step / HandOver);
            return;
        }
        if (voice.Gain > 0)
        {
            voice.Gain = (float)Math.Max(0, voice.Gain - step / HandOver);
            voice.Silence = Hush;
            return;
        }
        voice.Shots.Clear();
        if ((voice.Silence -= step) <= 0) Place(voice, bogie);
    }

    /// <summary>All bogies ahead of the near ones or behind them in one sound, as loud as all of them together would be.</summary>
    private void PlayFar(int side, int start, int count, Listener listener, double speed, double before, Knock[] knocks)
    {
        var voice = _far[side];
        var (from, to) = side == 0 ? (0, _first) : (_first + _near.Length, _bogies.Length);
        if (from >= to && voice.Level == 0) return;
        var left = voice.Emitter.Left.AsSpan(start, count);
        var gain = 0f;
        if (from < to)
        {
            voice.Bogie = side == 0 ? to - 1 : from;
            // Sound gets weaker with the square of the distance, and that of different bogies adds up by its power.
            var (power, place) = (0.0, 0.0);
            for (var b = from; b < to; b++)
            {
                var part = 1 / SquareOfDistance(_bogies[b].Behind, listener);
                power += part;
                place += part * _bogies[b].Behind;
            }
            voice.Emitter.Behind = place /= power;
            gain = (float)Math.Sqrt(power * SquareOfDistance(place, listener));
        }
        var values = ValuesOf(voice.Bogie);
        var (doppler, vehicle) = (DopplerOf(voice.Emitter.Behind, listener, speed), _vehicles[_bogies[voice.Bogie].Vehicle]);
        foreach (var (layer, player) in _farLayers[side]) player.Play(values, layer.IsFor(vehicle) ? 1 : 0, doppler, voice.Shots, left, default, _scratch);
        for (var b = from; b < to; b++)
        {
            var share = (float)Math.Sqrt(SquareOfDistance(voice.Emitter.Behind, listener) / SquareOfDistance(_bogies[b].Behind, listener)) / Math.Max(gain, 1e-3f);
            foreach (var axle in _bogies[b].Axles) Roll(axle, _farPlayers[side], ValuesOf(b), share, doppler, voice.Shots, before, count, knocks);
        }
        voice.Shots.Add(left, default);
        Ramp(voice, left, default, gain);
    }

    private static double SquareOfDistance(double behind, Listener listener) =>
        (behind - listener.Behind) * (behind - listener.Behind) + Math.Max(4, listener.Aside * listener.Aside);

    /// <summary>How much higher or lower a part of the train sounds because it comes nearer or goes away.</summary>
    private static double DopplerOf(double behind, Listener listener, double speed)
    {
        if (listener.Rides) return 1;
        // What is ahead of the listener goes away from him when the train runs forwards.
        var away = speed * (listener.Behind - behind) / Math.Sqrt(SquareOfDistance(behind, listener));
        return 1 / (1 + Math.Clamp(away / SpeedOfSound, -0.3, 0.3));
    }
}

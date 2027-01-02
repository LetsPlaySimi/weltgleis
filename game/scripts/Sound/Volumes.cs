using System;
using System.IO;
using System.Text.Json;
using Godot;
using Weltgleis.Core.Interface;

namespace Weltgleis.Game.Sound;

/// <summary>
/// The buses that all sound goes through, and how loud the player wants them. What comes from outside goes through "Outside", where
/// it becomes dull and quiet for somebody in the cab, and echoes in a tunnel.
/// </summary>
internal static class Volumes
{
    private const string Train = "Train";
    public const string Outside = "Outside", Inside = "Inside", Surroundings = "Surroundings", Interface = "Interface";

    // Like the sounds of the cab themselves: outside recordings compared with one from a cab (docs/sound.md).
    private const float CabQuieter = -16, CabDullAbove = 700, NotDullAbove = 20000; // dB, Hz
    private const float Echo = 0.35f;

    private static SoundSettings? _current;
    private static AudioEffectLowPassFilter? _dull;
    private static AudioEffectReverb? _echo;
    private static float _inCab = -1, _inTunnel = -1;

    private static string FilePath => ProjectSettings.GlobalizePath("user://sound.json");

    public static SoundSettings Current => _current ??= Load();

    private static SoundSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return SoundSettings.FromJson(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Ignoring {FilePath}: {e.Message}");
        }
        return new SoundSettings();
    }

    /// <summary>Makes the buses. Once, when the game starts.</summary>
    public static void SetUp()
    {
        foreach (var (name, into) in new[] { (Train, "Master"), (Outside, Train), (Inside, Train), (Surroundings, "Master"), (Interface, "Master") })
        {
            var bus = AudioServer.BusCount;
            AudioServer.AddBus();
            AudioServer.SetBusName(bus, name);
            AudioServer.SetBusSend(bus, into);
        }
        var outside = AudioServer.GetBusIndex(Outside);
        AudioServer.AddBusEffect(outside, _dull = new AudioEffectLowPassFilter { CutoffHz = NotDullAbove, Db = AudioEffectFilter.FilterDB.Filter12Db });
        AudioServer.AddBusEffect(outside, _echo = new AudioEffectReverb { RoomSize = 0.85f, Damping = 0.35f, Hipass = 0.1f, Dry = 1, Wet = 0 });
        // Nothing may clip, however much happens at once. In an ordinary drive it only takes the tips off the loudest blows.
        AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -1 });
        Hear(0, 0);
        Apply();
    }

    public static void Change(SoundSettings settings)
    {
        if (settings == Current) return;
        _current = settings;
        try
        {
            File.WriteAllText(FilePath, settings.ToJson());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"The sound settings could not be stored: {e.Message}");
        }
        Apply();
    }

    private static void Apply()
    {
        AudioServer.SetBusMute(0, Current.Muted);
        foreach (var (name, volume) in new[] { ("Master", Current.All), (Train, Current.Train), (Surroundings, Current.Surroundings), (Interface, Current.Interface) })
            AudioServer.SetBusVolumeLinear(AudioServer.GetBusIndex(name), (float)SoundSettings.GainOf(volume));
    }

    /// <summary>What is between the listener and the train.</summary>
    /// <param name="cab">From 0 outside to 1 in the cab.</param>
    /// <param name="tunnel">From 0 to 1.</param>
    public static void Hear(float cab, float tunnel)
    {
        var outside = AudioServer.GetBusIndex(Outside);
        if (cab != _inCab && _dull is not null)
        {
            _inCab = cab;
            _dull.CutoffHz = NotDullAbove * Mathf.Pow(CabDullAbove / NotDullAbove, cab);
            AudioServer.SetBusEffectEnabled(outside, 0, cab > 0);
            AudioServer.SetBusVolumeDb(outside, CabQuieter * cab);
        }
        if (tunnel != _inTunnel && _echo is not null)
        {
            _inTunnel = tunnel;
            _echo.Wet = Echo * tunnel;
            AudioServer.SetBusEffectEnabled(outside, 1, tunnel > 0);
        }
    }

    /// <summary>Lets go of the effects, before the engine goes.</summary>
    public static void Forget()
    {
        _dull?.Dispose();
        _echo?.Dispose();
        (_dull, _echo) = (null, null);
    }
}

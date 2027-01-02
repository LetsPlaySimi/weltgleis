using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Weltgleis.Core.Sound;
using Weltgleis.Geo.Trains;

namespace Weltgleis.Game.Sound;

/// <summary>Reads recordings and remembers them. Belongs into the background, because unpacking takes a second or two.</summary>
public sealed class SoundFiles
{
    private const string Own = "res://assets/sounds/";
    private readonly object _lock = new();
    private readonly Dictionary<string, SoundSet?> _vehicles = [];
    private SoundSet? _general;

    /// <summary>The sounds that all vehicles have in common.</summary>
    public SoundSet General()
    {
        lock (_lock) return _general ??= new SoundSet(SoundDefinition.FromJson(Library.SoundsOfAll()), name => Read(Own + name, isOwn: true));
    }

    /// <summary>What a vehicle has of its own, or null.</summary>
    public SoundSet? Of(StockVehicle vehicle)
    {
        if (vehicle.Sounds is not { } folder) return null;
        lock (_lock)
        {
            if (_vehicles.TryGetValue(folder, out var known)) return known;
            var file = Path.Combine(folder, SoundDefinition.FileName);
            try
            {
                return _vehicles[folder] = new SoundSet(SoundDefinition.FromJson(File.ReadAllText(file)), name => Read(Path.Combine(folder, SoundDefinition.Folder, name), isOwn: false));
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                GD.PushWarning($"{file}: {e.Message}");
                return _vehicles[folder] = null;
            }
        }
    }

    /// <summary>Forgets the sounds of vehicles that are not in the train, which also reads changed files again.</summary>
    public void Keep(IEnumerable<StockVehicle> train)
    {
        lock (_lock)
            foreach (var gone in _vehicles.Keys.Except(train.Select(v => v.Sounds).OfType<string>()).ToList()) _vehicles.Remove(gone);
    }

    private static SoundClip Read(string file, bool isOwn)
    {
        if (!isOwn && !File.Exists(file)) throw new FileNotFoundException($"{file} is missing.");
        if (file.EndsWith(".ogg", StringComparison.Ordinal))
        {
            using var ogg = (isOwn ? GD.Load<AudioStreamOggVorbis>(file) : AudioStreamOggVorbis.LoadFromFile(file)) ?? throw new InvalidDataException($"{file} cannot be read.");
            return Unpack(ogg, file);
        }
        if (!isOwn) return SoundClip.FromWav(File.ReadAllBytes(file));
        using var wav = GD.Load<AudioStreamWav>(file) ?? throw new InvalidDataException($"{file} cannot be read.");
        if (wav.Format != AudioStreamWav.FormatEnum.Format16Bits) throw new InvalidDataException($"{file} has to be imported without compression.");
        return SoundClip.FromSamples(wav.Data, wav.Stereo ? 2 : 1, wav.MixRate);
    }

    /// <summary>Plays a file into memory, as fast as the computer can.</summary>
    private static SoundClip Unpack(AudioStreamOggVorbis ogg, string file)
    {
        const int part = 1 << 15;
        var rate = (int)AudioServer.GetMixRate();
        var count = (int)(ogg.GetLength() * rate);
        if (count < rate / 10) throw new InvalidDataException($"{file} has no sound in it.");
        var (left, right) = (new short[count], new short[count]);
        ogg.Loop = false;
        using var playback = ogg.InstantiatePlayback();
        playback.Start();
        var same = true;
        for (var at = 0; at < count; at += part)
        {
            Background.Ending.ThrowIfCancellationRequested();
            var samples = playback.MixAudio(1, Math.Min(part, count - at));
            for (var i = 0; i < samples.Length && at + i < count; i++)
            {
                left[at + i] = (short)Math.Clamp(samples[i].X * 32767, -32768, 32767);
                right[at + i] = (short)Math.Clamp(samples[i].Y * 32767, -32768, 32767);
                same &= left[at + i] == right[at + i];
            }
        }
        return new SoundClip(rate, left, same ? null : right);
    }
}

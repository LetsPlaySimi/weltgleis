using System.Text.RegularExpressions;
using Weltgleis.Core.Cabin;
using Weltgleis.Core.Sound;

namespace Weltgleis.Geo.Trains;

/// <summary>
/// What the files of vehicles and liveries are called. The names of the parts of a model are fixed as well, because the
/// game has to find them. See docs/train-format.md.
/// </summary>
public static partial class VehicleFiles
{
    public const string Model = "model.glb", Textures = "textures";
    /// <summary>The vehicle from its left side with the front on the left, and from its right side.</summary>
    public const string Left = "left.png", Right = "right.png";
    /// <summary>The nodes for the bogies, and the beginning of the names of the wheelsets in them.</summary>
    public const string FrontBogie = "bogie_front", RearBogie = "bogie_rear", Axle = "axle";

    /// <summary>The nodes with everything that belongs to the cab at one end.</summary>
    public const string FrontCab = "cab_front", RearCab = "cab_rear";

    public const long LargestFile = 40_000_000, LargestArchive = 60_000_000, LargestSounds = 20_000_000; // bytes
    /// <summary>Of the pictures of the sides: pixels for a metre, and metres above the rails.</summary>
    public const int PictureScale = 40, PictureHeight = 6;

    [GeneratedRegex("^textures/([a-z0-9][a-z0-9_-]{0,59})\\.(png|jpg|webp)$")]
    private static partial Regex TexturePattern();

    /// <summary>A name for a livery of a vehicle. Ids have no dots, so it cannot be mistaken for a vehicle.</summary>
    public static string KeyOf(string vehicle, string livery) => $"{vehicle}.{livery}";

    /// <summary>A name for the sounds of a vehicle. They have an archive of their own, because versions of the game without sound refuse what they do not know.</summary>
    public static string SoundsOf(string vehicle) => $".sounds/{vehicle}";

    /// <summary>The material that a texture of a livery is for, or null if the path is not one of a texture.</summary>
    public static string? MaterialOf(string path) => TexturePattern().Match(path) is { Success: true } match ? match.Groups[1].Value : null;

    // Paths begin at the folder of the vehicle or of the livery. The liveries of a vehicle have archives of their own.
    internal static bool IsPart(string path) => path is VehicleInfo.FileName or VehicleInfo.PhysicsName or Model or LiveryInfo.FileName or Left or Right or CabDefinition.FileName
        || CabDefinition.IsPicture(path) || MaterialOf(path) is not null;

    internal static bool IsSoundPart(string path) => path == SoundDefinition.FileName
        || path.StartsWith(SoundDefinition.Folder + "/", StringComparison.Ordinal) && SoundDefinition.IsFile(path[(SoundDefinition.Folder.Length + 1)..]);
}

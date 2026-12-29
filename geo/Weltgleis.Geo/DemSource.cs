namespace Weltgleis.Geo;

/// <summary>Where official 1 m terrain tiles can be downloaded, and how they must be credited.</summary>
/// <param name="Index">Address of a document that names all tiles.</param>
public sealed record DemSource(string Id, string Folder, string Index, string Attribution)
{
    public static readonly DemSource NorthRhineWestphalia = new("nrw",
        "https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff/",
        "https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff/index.json",
        "Geobasis NRW (dl-de/zero-2.0)");

    public static readonly DemSource RhinelandPalatinate = new("rp",
        "https://geobasis-rlp.de/data/dgm1/current/tif/",
        "https://geobasis-rlp.de/data/dgm1/current/tif/",
        "©GeoBasis-DE / LVermGeoRP (2026), dl-de/by-2-0, https://www.lvermgeo.rlp.de [data modified]");

    public static DemSource? Find(string id) =>
        new[] { NorthRhineWestphalia, RhinelandPalatinate }.FirstOrDefault(s => s.Id == id);
}

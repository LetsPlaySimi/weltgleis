namespace Weltgleis.Geo;

/// <summary>Where official 1 m terrain tiles can be downloaded, and how they must be credited.</summary>
/// <param name="Index">Address of a document that names all tiles.</param>
/// <param name="Bounds">A box around the state, to know when it is worth looking.</param>
public sealed record DemSource(string Id, string Folder, string Index, string Attribution, GeoBox Bounds)
{
    public static readonly DemSource NorthRhineWestphalia = new("nrw",
        "https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff/",
        "https://www.opengeodata.nrw.de/produkte/geobasis/hm/dgm1_tiff/dgm1_tiff/index.json",
        "Geobasis NRW (dl-de/zero-2.0)", new GeoBox(50.32, 5.86, 52.54, 9.47));

    public static readonly DemSource RhinelandPalatinate = new("rp",
        "https://geobasis-rlp.de/data/dgm1/current/tif/",
        "https://geobasis-rlp.de/data/dgm1/current/tif/",
        "©GeoBasis-DE / LVermGeoRP (2026), dl-de/by-2-0, https://www.lvermgeo.rlp.de [data modified]",
        new GeoBox(48.96, 6.11, 50.95, 8.51));

    public static readonly IReadOnlyList<DemSource> All = [NorthRhineWestphalia, RhinelandPalatinate];

    public static DemSource? Find(string id) => All.FirstOrDefault(s => s.Id == id);
}

using System.Globalization;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

switch (args[0])
{
    case "extract":
        Track.Extract(args[1], args[2],
            (double.Parse(args[3]), double.Parse(args[4])),
            (double.Parse(args[5]), double.Parse(args[6])), args[7]);
        break;
    case "analyze":
        Analysis.Run(args[1], args[2]);
        break;
    default:
        throw new ArgumentException("Use extract or analyze.");
}

namespace GeoAlign.Core;

public static class DatasetCrsDetector
{
    // Called after the dataset has been successfully read and validated.
    public static string? Detect(string path, string? dataDir = null)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Dataset not found.", path);

        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".shp" => DetectShapefile(path, dataDir),
            ".gpkg" => GeoPackageIo.DetectCrs(path, dataDir),
            ".geojson" or ".gpx" or ".kml" => "EPSG:4326",
            _ => null
        };
    }

    private static string? DetectShapefile(string path, string? dataDir)
    {
        var prj = Path.ChangeExtension(path, ".prj");
        if (!File.Exists(prj))
            prj = Path.ChangeExtension(path, ".PRJ");
        return File.Exists(prj)
            ? CrsMetadata.IdentifyEpsg(File.ReadAllText(prj), dataDir)
            : null;
    }
}

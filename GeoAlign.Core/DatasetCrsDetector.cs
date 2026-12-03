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
        var prj = ShapefileIo.FindSidecarFile(path, ".prj");
        return prj is null ? null : CrsMetadata.IdentifyEpsg(File.ReadAllText(prj), dataDir);
    }

    /// <summary>Check actual metadata, even if it did not identify a unique EPSG code.</summary>
    public static void ValidateSelection(string path, string selectedCrs, string? dataDir = null)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".shp": ShapefileIo.ValidateSourceCrs(path, selectedCrs, dataDir); break;
            case ".gpkg": GeoPackageIo.ValidateSourceCrs(path, selectedCrs, dataDir); break;
            case ".geojson" or ".gpx" or ".kml":
                if (!CrsMetadata.AreEquivalent("EPSG:4326", selectedCrs, dataDir))
                    throw new InvalidDataException("The geographic format requires WGS84 coordinates.");
                break;
        }
    }
}

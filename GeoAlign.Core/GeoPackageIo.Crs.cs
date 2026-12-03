namespace GeoAlign.Core;

public static unsafe partial class GeoPackageIo
{
    public static string? DetectCrs(string path, string? dataDir = null)
    {
        void* db = null;
        try
        {
            Check(SqliteOpenV2(path, out db, 1, null), db, "Open GeoPackage CRS metadata");
            var layers = Query(db, "SELECT srs_id FROM gpkg_geometry_columns;", 1);
            if (layers.Count == 0)
                return null;
            if (layers.Count != 1)
                throw new NotSupportedException("GeoPackage import currently requires exactly one feature layer.");
            if (!int.TryParse(layers[0][0], out var srsId))
                throw new InvalidDataException("Invalid GeoPackage SRS ID.");
            if (srsId is -1 or 0)
                return null;

            var hasWkt2 = Query(db, "PRAGMA table_info(gpkg_spatial_ref_sys);", 6)
                .Any(row => row[1].Equals("definition_12_063", StringComparison.OrdinalIgnoreCase));
            var definitionColumn = hasWkt2
                ? "COALESCE(NULLIF(NULLIF(definition_12_063,'undefined'),''),definition)"
                : "definition";
            var definitions = Query(db,
                $"SELECT {definitionColumn} FROM gpkg_spatial_ref_sys WHERE srs_id={srsId};", 1);
            if (definitions.Count != 1)
                throw new InvalidDataException("GeoPackage CRS definition is missing.");
            return CrsMetadata.IdentifyEpsg(definitions[0][0], dataDir);
        }
        finally
        {
            if (db != null) SqliteClose(db);
        }
    }
}

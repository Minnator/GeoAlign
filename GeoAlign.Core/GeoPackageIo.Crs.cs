#region

using System.Globalization;

#endregion

namespace GeoAlign.Core;

public static unsafe partial class GeoPackageIo
{
   public static string? DetectCrs(string path, string? dataDir = null)
   {
      void* db = null;
      try
      {
         Check(SqliteOpenV2(path, out db, 1, null), db, "Open GeoPackage CRS metadata");
         var layers = ReadUniformFeatureLayers(db);
         if (layers.Count == 0)
            return null;

         if (!int.TryParse(layers[0][2], out var srsId))
            throw new InvalidDataException("Invalid GeoPackage SRS ID.");

         if (srsId is -1 or 0)
            return null;

         var hasWkt2 = Query(db, "PRAGMA table_info(gpkg_spatial_ref_sys);", 6)
           .Any(row => row[1].Equals("definition_12_063", StringComparison.OrdinalIgnoreCase));
         var definitionColumn = hasWkt2
                                   ? "COALESCE(NULLIF(NULLIF(definition_12_063,'undefined'),''),definition)"
                                   : "definition";
         var definitions = Query(db,
                                 $"SELECT {definitionColumn} FROM gpkg_spatial_ref_sys WHERE srs_id={srsId};",
                                 1);
         if (definitions.Count != 1)
            throw new InvalidDataException("GeoPackage CRS definition is missing.");

         return CrsMetadata.IdentifyEpsg(definitions[0][0], dataDir);
      }
      finally
      {
         if (db != null)
            SqliteClose(db);
      }
   }

   internal static void ValidateSourceCrs(string path, string selectedCrs, string? dataDir)
   {
      void* db = null;
      try
      {
         Check(SqliteOpenV2(path, out db, 1, null), db, "Open GeoPackage CRS metadata");
         var layers = ReadUniformFeatureLayers(db);
         if (layers.Count == 0)
            throw new InvalidDataException("GeoPackage contains no feature layers.");

         var srsId = int.Parse(layers[0][2], CultureInfo.InvariantCulture);
         var hasWkt2 = Query(db, "PRAGMA table_info(gpkg_spatial_ref_sys);", 6)
           .Any(r => r[1].Equals("definition_12_063", StringComparison.OrdinalIgnoreCase));
         var column = hasWkt2 ? "COALESCE(NULLIF(NULLIF(definition_12_063,'undefined'),''),definition)" : "definition";
         var definitions = Query(db, $"SELECT {column} FROM gpkg_spatial_ref_sys WHERE srs_id={srsId};", 1);
         if (definitions.Count != 1)
            throw new InvalidDataException("GeoPackage CRS definition is missing.");

         ValidateSourceDefinition(srsId, definitions[0][0], selectedCrs, dataDir);
      }
      finally
      {
         if (db != null)
            SqliteClose(db);
      }
   }

   private static void ValidateSourceDefinition(int srsId, string definition, string selectedCrs, string? dataDir)
   {
      if (srsId is -1 or 0)
      {
         var unit = CrsMetadata.GetCoordinateUnit(selectedCrs, dataDir);
         if (!unit.HasValue || unit.Value.IsAngular != (srsId == 0))
            throw new InvalidDataException("Selected CRS conflicts with the undefined Cartesian/geographic GeoPackage SRS type.");
      }
      else if (!CrsMetadata.AreEquivalent(definition, selectedCrs, dataDir))
         throw new InvalidDataException("Selected source CRS does not match the GeoPackage CRS.");
   }
}
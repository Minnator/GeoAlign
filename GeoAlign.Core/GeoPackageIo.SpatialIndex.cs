#region

using System.Globalization;
using System.Text.RegularExpressions;

#endregion

namespace GeoAlign.Core;

public static unsafe partial class GeoPackageIo
{
   private sealed record SpatialIndexState(string Table, List<string[]> Triggers);

   // Work exclusively on the temporary database inside the enclosing transaction.
   // SQLite itself has no ST_MinX/MaxX functions. Temporarily remove only a complete
   // recognized GeoPackage RTree trigger set, rebuild the index, then restore its SQL.
   private static SpatialIndexState? PrepareSpatialIndex(void* db, string table, string column)
   {
      var index = $"rtree_{table}_{column}";
      var tableValue = Literal(table);
      var triggers = Query(db, $"SELECT name,sql FROM sqlite_master WHERE type='trigger' AND tbl_name={tableValue} COLLATE NOCASE ORDER BY name;", 2);
      var indexRows = Query(db, $"SELECT sql FROM sqlite_master WHERE type='table' AND name={Literal(index)} COLLATE NOCASE;", 1);
      var extensions = Query(db, "SELECT name FROM sqlite_master WHERE type='table' AND name='gpkg_extensions';", 1).Count == 0
                          ? new()
                          : Query(db, $"SELECT column_name,extension_name,scope FROM gpkg_extensions WHERE table_name={tableValue} COLLATE NOCASE;", 3);

      if (extensions.Count == 0 && indexRows.Count == 0 && triggers.Count == 0)
         return null;

      if (extensions.Any(r => r[1] == "gpkg_rtree_index") &&
          Query(db, "SELECT sqlite_compileoption_used('ENABLE_RTREE');", 1)[0][0] != "1")
         throw new NotSupportedException("The native SQLite library has no RTree support. Use CSV or an RTree-enabled SQLite build.");
      if (extensions.Count != 1 ||
          extensions[0][0] != column ||
          extensions[0][1] != "gpkg_rtree_index" ||
          extensions[0][2] != "write-only" ||
          indexRows.Count != 1 ||
          !Regex.IsMatch(indexRows[0][0], @"\bUSING\s+rtree\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
         throw new NotSupportedException("Unsupported GeoPackage feature extension, trigger or spatial index.");

      var fields = Query(db, $"PRAGMA table_info({Identifier(index)});", 6).Select(r => r[1]).ToArray();
      if (!fields.SequenceEqual(new[] { "id", "minx", "maxx", "miny", "maxy" }, StringComparer.OrdinalIgnoreCase))
         throw new NotSupportedException("Non-standard GeoPackage RTree schema.");

      var primary = Query(db, $"PRAGMA table_info({Identifier(table)});", 6).Where(r => r[5] != "0").ToArray();
      if (primary.Length != 1 || primary[0][5] != "1" || !primary[0][2].Equals("INTEGER", StringComparison.OrdinalIgnoreCase))
         throw new NotSupportedException("A spatially indexed layer requires an INTEGER PRIMARY KEY.");

      var names = triggers.Select(r => r[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
      var oldNames = new[] { "insert", "update1", "update2", "update3", "update4", "delete" };
      var newNames = new[] { "insert", "update2", "update4", "update5", "update6", "update7", "delete" };
      bool Matches(string[] suffixes) => names.SetEquals(suffixes.Select(s => $"{index}_{s}"));
      if ((!Matches(oldNames) && !Matches(newNames)) ||
          triggers.Any(r => string.IsNullOrWhiteSpace(r[1]) || !r[1].Contains(index, StringComparison.OrdinalIgnoreCase)))
         throw new NotSupportedException("Unsupported or incomplete GeoPackage RTree trigger set.");

      foreach (var trigger in triggers)
         Execute(db, $"DROP TRIGGER {Identifier(trigger[0])};");
      Execute(db, $"DELETE FROM {Identifier(index)};");
      return new(index, triggers);
   }

   private static void InsertSpatialIndexRow(void* db,
                                             SpatialIndexState index,
                                             long id,
                                             double minX,
                                             double minY,
                                             double maxX,
                                             double maxY)
   {
      // SQLite RTree coordinates are stored as outward-rounded 32-bit floats.
      if (Math.Abs(minX) >= float.MaxValue ||
          Math.Abs(minY) >= float.MaxValue ||
          Math.Abs(maxX) >= float.MaxValue ||
          Math.Abs(maxY) >= float.MaxValue)
         throw new InvalidDataException("Coordinate range is too large for the GeoPackage RTree index.");

      Execute(db,
              $"INSERT INTO {Identifier(index.Table)} (id,minx,maxx,miny,maxy) VALUES ({id.ToString(CultureInfo.InvariantCulture)},{NumberOrNull(minX)},{NumberOrNull(maxX)},{NumberOrNull(minY)},{NumberOrNull(maxY)});");
   }

   private static void RestoreSpatialIndex(void* db, SpatialIndexState? index)
   {
      if (index is null)
         return;

      foreach (var trigger in index.Triggers)
         Execute(db, trigger[1]);
   }
}
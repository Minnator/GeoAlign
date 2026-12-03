#region

using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#endregion

namespace GeoAlign.Core;

public static unsafe partial class GeoPackageIo
{
   private const string SQLITE_LIB = "sqlite3";
   private const int SQLITE_OK = 0;
   private const int SQLITE_ROW = 100;
   private const int SQLITE_DONE = 101;

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_open_v2", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteOpenV2(string filename, out void* db, int flags, void* vfs);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_errmsg")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial byte* SqliteErrmsg(void* db);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_backup_init", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial void* SqliteBackupInit(void* destination, string destinationName, void* source, string sourceName);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_backup_step")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteBackupStep(void* backup, int pages);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_backup_finish")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteBackupFinish(void* backup);

   static GeoPackageIo()
   {
      NativeLibraryResolver.EnsureRegistered();
   }

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_open", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteOpen(string filename, out void* db);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_close")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteClose(void* db);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_exec", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteExec(void* db, string sql, void* cb, void* arg, void** errMsg);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_prepare_v2", StringMarshalling = StringMarshalling.Utf8)]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqlitePrepare(void* db, string sql, int nByte, out void* stmt, void** tail);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_step")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteStep(void* stmt);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_reset")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteReset(void* stmt);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_finalize")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteFinalize(void* stmt);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_column_text")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial byte* SqliteColumnText(void* stmt, int col);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_column_blob")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial byte* SqliteColumnBlob(void* stmt, int col);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_column_bytes")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteColumnBytes(void* stmt, int col);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_column_int64")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial long SqliteColumnInt64(void* stmt, int col);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_bind_blob")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteBindBlob(void* stmt, int index, void* data, int nBytes, void* destructor);

   [LibraryImport(SQLITE_LIB, EntryPoint = "sqlite3_bind_int64")]
   [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
   private static partial int SqliteBindInt64(void* stmt, int index, long value);

   public static List<NamedPoint> ReadPointFeatures(string gpkgPath)
   {
      var points = new List<NamedPoint>();
      if (SqliteOpenV2(gpkgPath, out var db, 1, null) != SQLITE_OK)
      {
         var error = Failure(db, "Open GeoPackage");
         if (db != null)
            SqliteClose(db);
         throw error;
      }

      try
      {
         var layers = ReadUniformFeatureLayers(db);
         foreach (var layer in layers)
         {
            var table = layer[0];
            var col = layer[1];
            var sourceId = int.Parse(layer[2], CultureInfo.InvariantCulture);
            var sql = $"SELECT rowid, {Identifier(col)} FROM {Identifier(table)} WHERE {Identifier(col)} IS NOT NULL ORDER BY rowid";
            Check(SqlitePrepare(db, sql, -1, out var stmt, null), db, "Read point features");
            try
            {
               int rc;
               while ((rc = SqliteStep(stmt)) == SQLITE_ROW)
               {
                  var rowId = SqliteColumnInt64(stmt, 0);
                  var blobPtr = SqliteColumnBlob(stmt, 1);
                  var blobLen = SqliteColumnBytes(stmt, 1);
                  if (blobPtr == null || blobLen < 8)
                     throw new InvalidDataException("Invalid GeoPackage geometry.");

                  var span = new ReadOnlySpan<byte>(blobPtr, blobLen);
                  if (span[0] != (byte)'G' ||
                      span[1] != (byte)'P' ||
                      span[2] != 0 ||
                      (span[3] & 0xE0) != 0 ||
                      ((span[3] >> 1) & 7) > 4)
                     throw new InvalidDataException("Unsupported GeoPackage geometry header.");

                  var id = (span[3] & 1) == 1 ? BinaryPrimitives.ReadInt32LittleEndian(span[4..8]) : BinaryPrimitives.ReadInt32BigEndian(span[4..8]);
                  if (id != sourceId)
                     throw new InvalidDataException("Geometry SRS ID does not match its layer.");

                  if (TryReadGpkgPoint(span, out var pt))
                  {
                     // Preserve historical IDs for single-layer files. Length prefix prevents
                     // collisions in multi-layer files even if table names contain separators.
                     var pointId = layers.Count == 1 ? $"GPKG_{rowId}" : $"GPKG_{table.Length}:{table}:{rowId}";
                     points.Add(new(pointId, pt));
                  }
               }

               Check(rc, db, "Read point features", SQLITE_DONE);
            }
            finally
            {
               SqliteFinalize(stmt);
            }
         }
      }
      finally
      {
         SqliteClose(db);
      }

      return points;
   }

   // Export only supported standard feature layers. Work on a snapshot and publish it
   // only after every geometry and its metadata have been updated successfully.
   public static void TransformFile(string inputPath,
                                    string outputPath,
                                    PointTransformAction transform,
                                    string? sourceCrs = null,
                                    string? targetCrs = null,
                                    string? dataDir = null)
   {
      if (sourceCrs is not null && targetCrs is null)
         throw new ArgumentException("Supply both source and target CRS for reprojection.");

      outputPath = Path.GetFullPath(outputPath);
      if (!File.Exists(inputPath))
         throw new FileNotFoundException("GeoPackage not found.", inputPath);
      if (File.Exists(outputPath) ||
          File.Exists(outputPath + "-wal") ||
          File.Exists(outputPath + "-shm") ||
          File.Exists(outputPath + "-journal"))
         throw new IOException("Choose a new GeoPackage output filename.");

      var temporaryPath = Path.Combine(Path.GetDirectoryName(outputPath)!, $".geoalign-{Guid.NewGuid():N}.gpkg");
      void* source = null;
      void* db = null;
      try
      {
         Check(SqliteOpenV2(inputPath, out source, 1, null), source, "Open source");
         Check(SqliteOpen(temporaryPath, out db), db, "Open export");
         var backup = SqliteBackupInit(db, "main", source, "main");
         if (backup == null)
            throw Failure(db, "Create database snapshot");

         int step;
         int finish;
         try
         {
            step = SqliteBackupStep(backup, -1);
         }
         finally
         {
            finish = SqliteBackupFinish(backup);
         }

         Check(step, db, "Copy database", SQLITE_DONE);
         Check(finish, db, "Finish database snapshot");
         SqliteClose(source);
         source = null;

         var journalMode = Query(db, "PRAGMA journal_mode=DELETE;", 1);
         if (journalMode.Count != 1 || !journalMode[0][0].Equals("delete", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Could not disable WAL for the exported snapshot.");

         Execute(db, "PRAGMA foreign_keys=ON;");
         Execute(db, "BEGIN IMMEDIATE;");
         try
         {
            var layers = ReadUniformFeatureLayers(db);
            if (layers.Count == 0)
               throw new NotSupportedException("GeoPackage contains no feature layers.");

            foreach (var layer in layers)
               TransformFeatureLayer(db, layer, transform, sourceCrs, targetCrs, dataDir);
            if (Query(db, "PRAGMA foreign_key_check;", 4).Count != 0)
               throw new InvalidDataException("GeoPackage contains inconsistent foreign keys.");

            Execute(db, "COMMIT;");
         }
         catch
         {
            SqliteExec(db, "ROLLBACK;", null, null, null);
            throw;
         }

         Check(SqliteClose(db), db, "Close output");
         db = null;
         File.Move(temporaryPath, outputPath);
      }
      finally
      {
         if (source != null)
            SqliteClose(source);
         if (db != null)
            SqliteClose(db);
         foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
            File.Delete(temporaryPath + suffix);
      }
   }

   private static void TransformFeatureLayer(void* db,
                                             string[] layer,
                                             PointTransformAction transform,
                                             string? sourceCrs,
                                             string? targetCrs,
                                             string? dataDir)
   {
      var table = layer[0];
      var col = layer[1];
      var sourceId = int.Parse(layer[2], CultureInfo.InvariantCulture);
      var tableSql = Identifier(table);
      var colSql = Identifier(col);
      var tableValue = Literal(table);
      var index = PrepareSpatialIndex(db, table, col);
      var contents = Query(db, $"SELECT srs_id FROM gpkg_contents WHERE table_name={tableValue} AND data_type='features';", 1);
      if (contents.Count != 1 || contents[0][0] != sourceId.ToString(CultureInfo.InvariantCulture))
         throw new InvalidDataException("GeoPackage feature CRS metadata is inconsistent.");

      var hasWkt2 = Query(db, "PRAGMA table_info(gpkg_spatial_ref_sys);", 6)
        .Any(r => r[1].Equals("definition_12_063", StringComparison.OrdinalIgnoreCase));
      var definitionSql = hasWkt2 ? "COALESCE(NULLIF(NULLIF(definition_12_063,'undefined'),''),definition)" : "definition";
      var definitions = Query(db, $"SELECT {definitionSql} FROM gpkg_spatial_ref_sys WHERE srs_id={sourceId};", 1);
      if (definitions.Count != 1)
         throw new InvalidDataException("GeoPackage source CRS definition is missing.");

      var targetId = sourceId;
      if (targetCrs != null)
      {
         if (sourceCrs is not null)
            ValidateSourceDefinition(sourceId, definitions[0][0], sourceCrs, dataDir);
         else if (sourceId is not (-1 or 0) && !CrsMetadata.AreEquivalent(definitions[0][0], targetCrs, dataDir))
            throw new InvalidDataException("Cannot relabel a defined GeoPackage CRS during alignment.");

         targetId = EnsureTargetCrs(db, targetCrs, dataDir, hasWkt2, definitionSql);
      }

      var rows = new List<(long RowId, byte[] Blob, double MinX, double MinY, double MaxX, double MaxY)>();
      double minX = double.PositiveInfinity,
             minY = double.PositiveInfinity;
      double maxX = double.NegativeInfinity,
             maxY = double.NegativeInfinity;
      Check(SqlitePrepare(db, $"SELECT rowid, {colSql} FROM {tableSql} WHERE {colSql} IS NOT NULL;", -1, out var select, null), db, "Read geometries");
      try
      {
         int rc;
         while ((rc = SqliteStep(select)) == SQLITE_ROW)
         {
            var ptr = SqliteColumnBlob(select, 1);
            var length = SqliteColumnBytes(select, 1);
            if (ptr == null || length < 8)
               throw new InvalidDataException("Invalid GeoPackage geometry.");

            var blob = new ReadOnlySpan<byte>(ptr, length).ToArray();
            double rowMinX = double.PositiveInfinity,
                   rowMinY = double.PositiveInfinity;
            double rowMaxX = double.NegativeInfinity,
                   rowMaxY = double.NegativeInfinity;
            TransformGpkgBlob(blob, transform, sourceId, targetId, ref rowMinX, ref rowMinY, ref rowMaxX, ref rowMaxY);
            if (double.IsFinite(rowMinX))
            {
               minX = Math.Min(minX, rowMinX);
               minY = Math.Min(minY, rowMinY);
               maxX = Math.Max(maxX, rowMaxX);
               maxY = Math.Max(maxY, rowMaxY);
            }

            rows.Add((SqliteColumnInt64(select, 0), blob, rowMinX, rowMinY, rowMaxX, rowMaxY));
         }

         Check(rc, db, "Read geometries", SQLITE_DONE);
      }
      finally
      {
         SqliteFinalize(select);
      }

      Check(SqlitePrepare(db, $"UPDATE {tableSql} SET {colSql}=?1 WHERE rowid=?2;", -1, out var update, null), db, "Prepare geometry update");
      try
      {
         foreach (var (rowId, blob, rowMinX, rowMinY, rowMaxX, rowMaxY) in rows)
         {
            fixed (byte* ptr = blob)
            {
               // SQLITE_TRANSIENT makes SQLite copy the pinned buffer.
               Check(SqliteBindBlob(update, 1, ptr, blob.Length, (void*)(nint)(-1)), db, "Bind geometry");
               Check(SqliteBindInt64(update, 2, rowId), db, "Bind row ID");
               Check(SqliteStep(update), db, "Update geometry", SQLITE_DONE);
               Check(SqliteReset(update), db, "Reset geometry update");
            }

            if (index is not null && double.IsFinite(rowMinX))
               InsertSpatialIndexRow(db, index, rowId, rowMinX, rowMinY, rowMaxX, rowMaxY);
         }
      }
      finally
      {
         SqliteFinalize(update);
      }

      RestoreSpatialIndex(db, index);
      Execute(db, $"UPDATE gpkg_geometry_columns SET srs_id={targetId} WHERE table_name={tableValue};");
      Execute(db,
              $"UPDATE gpkg_contents SET srs_id={targetId}, min_x={NumberOrNull(minX)}, min_y={NumberOrNull(minY)}, max_x={NumberOrNull(maxX)}, max_y={NumberOrNull(maxY)}, last_change=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE table_name={tableValue};");
   }

   private static int EnsureTargetCrs(void* db, string target, string? dataDir, bool hasWkt2, string definitionSql)
   {
      if (!target.StartsWith("EPSG:", StringComparison.OrdinalIgnoreCase) ||
          !int.TryParse(target.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var code) ||
          code <= 0)
         throw new NotSupportedException("GeoPackage export currently requires an EPSG target CRS.");

      var matches = Query(db,
                          $"SELECT srs_id,{definitionSql} FROM gpkg_spatial_ref_sys WHERE upper(organization)='EPSG' AND organization_coordsys_id={code};",
                          2);
      if (matches.Count > 1)
         throw new InvalidDataException("Ambiguous target CRS in GeoPackage.");

      if (matches.Count == 1)
      {
         if (!CrsMetadata.AreEquivalent(matches[0][1], target, dataDir))
            throw new InvalidDataException("Existing target CRS definition does not match its EPSG code.");

         return int.Parse(matches[0][0], CultureInfo.InvariantCulture);
      }

      if (Query(db, $"SELECT srs_id FROM gpkg_spatial_ref_sys WHERE srs_id={code};", 1).Count != 0)
         throw new NotSupportedException("Target EPSG code conflicts with an existing local GeoPackage SRS ID.");

      var wkt = CrsMetadata.GetOgcWkt(target, dataDir);
      var wktColumn = hasWkt2 ? ",definition_12_063" : "";
      var wktValue = hasWkt2 ? "," + Literal(CrsMetadata.GetWkt2(target, dataDir)) : "";
      Execute(db,
              $"INSERT INTO gpkg_spatial_ref_sys (srs_name,srs_id,organization,organization_coordsys_id,definition{wktColumn}) VALUES ({Literal(target)},{code},'EPSG',{code},{Literal(wkt)}{wktValue});");
      return code;
   }

   private static string NumberOrNull(double value) => double.IsFinite(value) ? value.ToString("R", CultureInfo.InvariantCulture) : "NULL";
   private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
   private static string Identifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

   private static Exception Failure(void* db, string operation)
      => new InvalidOperationException($"{operation}: {(db == null ? "SQLite error" : ReadUtf8String(SqliteErrmsg(db)))}");

   private static void Check(int result, void* db, string operation, int expected = SQLITE_OK)
   {
      if (result != expected)
         throw Failure(db, operation + $" (SQLite {result})");
   }

   private static void Execute(void* db, string sql) => Check(SqliteExec(db, sql, null, null, null), db, "Execute SQL");

   private static List<string[]> Query(void* db, string sql, int columns)
   {
      Check(SqlitePrepare(db, sql, -1, out var stmt, null), db, "Prepare SQL");
      try
      {
         var result = new List<string[]>();
         int rc;
         while ((rc = SqliteStep(stmt)) == SQLITE_ROW)
         {
            var row = new string[columns];
            for (var i = 0; i < columns; i++)
               row[i] = ReadUtf8String(SqliteColumnText(stmt, i));
            result.Add(row);
         }

         Check(rc, db, "Read SQL results", SQLITE_DONE);
         return result;
      }
      finally
      {
         SqliteFinalize(stmt);
      }
   }

   private static List<string[]> ReadUniformFeatureLayers(void* db)
   {
      var layers = Query(db, "SELECT table_name,column_name,srs_id FROM gpkg_geometry_columns ORDER BY table_name,column_name;", 3);
      if (layers.Any(r => string.IsNullOrEmpty(r[0]) ||
                          string.IsNullOrEmpty(r[1]) ||
                          !int.TryParse(r[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
         throw new InvalidDataException("Invalid GeoPackage layer metadata.");
      if (layers.Select(r => r[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != layers.Count)
         throw new NotSupportedException("Only one geometry column per feature layer is supported.");
      if (layers.Select(r => r[2]).Distinct(StringComparer.Ordinal).Count() > 1)
         throw new NotSupportedException("GeoPackage feature layers must use the same SRS ID.");

      return layers;
   }

   private static string ReadUtf8String(byte* ptr) => ptr == null ? string.Empty : Marshal.PtrToStringUTF8((nint)ptr) ?? string.Empty;

   private static int GetGpkgHeaderLength(ReadOnlySpan<byte> blob, out bool littleEndian, out int envelopeBytes)
   {
      littleEndian = (blob[3] & 1) == 1;
      var envCode = (blob[3] >> 1) & 0x07;
      envelopeBytes = envCode switch
      {
         1 => 32,
         2 or 3 => 48,
         4 => 64,
         _ => 0,
      };
      return 8 + envelopeBytes;
   }

   private static bool TryReadGpkgPoint(ReadOnlySpan<byte> blob, out Point2D pt)
   {
      pt = default;
      if (blob[0] != (byte)'G' || blob[1] != (byte)'P')
         return false;

      var offset = GetGpkgHeaderLength(blob, out _, out _);
      if (offset + 21 > blob.Length)
         return false;

      var wkb = blob[offset..];
      var le = wkb[0] == 1;
      var type = (le ? BinaryPrimitives.ReadUInt32LittleEndian(wkb[1..5]) : BinaryPrimitives.ReadUInt32BigEndian(wkb[1..5])) % 1000;
      if (type != 1)
         return false;

      var x = le ? BinaryPrimitives.ReadDoubleLittleEndian(wkb[5..13]) : BinaryPrimitives.ReadDoubleBigEndian(wkb[5..13]);
      var y = le ? BinaryPrimitives.ReadDoubleLittleEndian(wkb[13..21]) : BinaryPrimitives.ReadDoubleBigEndian(wkb[13..21]);
      if (!double.IsFinite(x) || !double.IsFinite(y))
         return false;

      pt = new(x, y);
      return true;
   }

   private static void TransformGpkgBlob(Span<byte> blob,
                                         PointTransformAction transform,
                                         int sourceId,
                                         int targetId,
                                         ref double layerMinX,
                                         ref double layerMinY,
                                         ref double layerMaxX,
                                         ref double layerMaxY)
   {
      if (blob.Length < 8 ||
          blob[0] != (byte)'G' ||
          blob[1] != (byte)'P' ||
          blob[2] != 0 ||
          (blob[3] & 0xE0) != 0 ||
          ((blob[3] >> 1) & 7) > 4)
         throw new InvalidDataException("Unsupported GeoPackage geometry header.");

      var offset = GetGpkgHeaderLength(blob, out var headerLe, out var envBytes);
      if (offset >= blob.Length)
         throw new InvalidDataException("Truncated GeoPackage geometry.");

      var currentId = headerLe ? BinaryPrimitives.ReadInt32LittleEndian(blob[4..8]) : BinaryPrimitives.ReadInt32BigEndian(blob[4..8]);
      if (currentId != sourceId)
         throw new InvalidDataException("Geometry SRS ID does not match its layer.");

      if (headerLe)
         BinaryPrimitives.WriteInt32LittleEndian(blob[4..8], targetId);
      else
         BinaryPrimitives.WriteInt32BigEndian(blob[4..8], targetId);

      double minX = double.PositiveInfinity,
             minY = double.PositiveInfinity;
      double maxX = double.NegativeInfinity,
             maxY = double.NegativeInfinity;
      TransformWkb(blob, ref offset, transform, ref minX, ref minY, ref maxX, ref maxY);
      if (offset != blob.Length)
         throw new InvalidDataException("Unexpected trailing geometry bytes.");
      if ((blob[3] & 0x10) != 0 && double.IsFinite(minX))
         throw new InvalidDataException("Geometry marked empty contains coordinates.");

      if (envBytes >= 32 && double.IsFinite(minX))
      {
         var env = blob.Slice(8, 32);
         WriteDouble(env[..8], minX, headerLe);
         WriteDouble(env.Slice(8, 8), maxX, headerLe);
         WriteDouble(env.Slice(16, 8), minY, headerLe);
         WriteDouble(env.Slice(24, 8), maxY, headerLe);
      }

      if (double.IsFinite(minX))
      {
         layerMinX = Math.Min(layerMinX, minX);
         layerMinY = Math.Min(layerMinY, minY);
         layerMaxX = Math.Max(layerMaxX, maxX);
         layerMaxY = Math.Max(layerMaxY, maxY);
      }
   }

   private static void WriteDouble(Span<byte> bytes, double value, bool littleEndian)
   {
      if (littleEndian)
         BinaryPrimitives.WriteDoubleLittleEndian(bytes, value);
      else
         BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
   }

   private static void TransformWkb(
      Span<byte> buf,
      ref int offset,
      PointTransformAction transform,
      ref double minX,
      ref double minY,
      ref double maxX,
      ref double maxY,
      int depth = 0)
   {
      if (depth > 64)
         throw new InvalidDataException("WKB nesting is too deep.");
      if (offset < 0 || buf.Length - offset < 5 || buf[offset] > 1)
         throw new InvalidDataException("Invalid WKB header.");

      var le = buf[offset++] == 1;
      var rawType = le ? BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset, 4)) : BinaryPrimitives.ReadUInt32BigEndian(buf.Slice(offset, 4));
      offset += 4;

      var baseType = rawType % 1000;
      var dimCode = rawType / 1000;
      if (dimCode > 3)
         throw new NotSupportedException("Unsupported WKB dimensionality.");

      var pointBytes = dimCode switch
      {
         1 or 2 => 24,
         3 => 32,
         _ => 16,
      };

      switch (baseType)
      {
         case 1: // Point
            TransformPointSequence(buf, ref offset, 1, pointBytes, le, transform, ref minX, ref minY, ref maxX, ref maxY, true);
            break;

         case 2: // LineString
         {
            var count = ReadInt(buf, ref offset, le);
            TransformPointSequence(buf, ref offset, count, pointBytes, le, transform, ref minX, ref minY, ref maxX, ref maxY);
            break;
         }

         case 3: // Polygon
         {
            var rings = ReadInt(buf, ref offset, le);
            for (var r = 0; r < rings; r++)
            {
               var count = ReadInt(buf, ref offset, le);
               TransformPointSequence(buf, ref offset, count, pointBytes, le, transform, ref minX, ref minY, ref maxX, ref maxY);
            }

            break;
         }

         case 4 or 5 or 6 or 7: // Multi* and GeometryCollection
         {
            var numGeoms = ReadInt(buf, ref offset, le);
            for (var g = 0; g < numGeoms; g++)
               TransformWkb(buf, ref offset, transform, ref minX, ref minY, ref maxX, ref maxY, depth + 1);
            break;
         }
         default:
            throw new NotSupportedException($"Unsupported WKB geometry type {baseType}.");
      }
   }

   private static void TransformPointSequence(
      Span<byte> buf,
      ref int offset,
      int count,
      int pointBytes,
      bool le,
      PointTransformAction transform,
      ref double minX,
      ref double minY,
      ref double maxX,
      ref double maxY,
      bool allowEmptyPoint = false)
   {
      if (count < 0 || count > (buf.Length - offset) / pointBytes)
         throw new InvalidDataException("Truncated WKB coordinate sequence.");

      if (count == 0)
         return;

      if (!allowEmptyPoint && le && BitConverter.IsLittleEndian && pointBytes == 16)
      {
         var points = MemoryMarshal.Cast<byte, Point2D>(buf.Slice(offset, count * 16));
         foreach (var p in points)
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
               throw new InvalidDataException("Invalid WKB coordinates.");

         transform(points);
         foreach (var p in points)
         {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
               throw new InvalidDataException("Transformation produced invalid coordinates.");

            UpdateBounds(p, ref minX, ref minY, ref maxX, ref maxY);
         }

         offset += count * 16;
         return;
      }

      Span<Point2D> point = stackalloc Point2D[1];
      for (var i = 0; i < count; i++)
      {
         var slice = buf.Slice(offset, 16);
         var x = le ? BinaryPrimitives.ReadDoubleLittleEndian(slice[..8]) : BinaryPrimitives.ReadDoubleBigEndian(slice[..8]);
         var y = le ? BinaryPrimitives.ReadDoubleLittleEndian(slice[8..]) : BinaryPrimitives.ReadDoubleBigEndian(slice[8..]);
         if (allowEmptyPoint && double.IsNaN(x) && double.IsNaN(y))
         {
            offset += pointBytes;
            continue;
         }

         if (!double.IsFinite(x) || !double.IsFinite(y))
            throw new InvalidDataException("Invalid WKB coordinates.");

         point[0] = new(x, y);
         transform(point);
         if (!double.IsFinite(point[0].X) || !double.IsFinite(point[0].Y))
            throw new InvalidDataException("Transformation produced invalid coordinates.");

         UpdateBounds(point[0], ref minX, ref minY, ref maxX, ref maxY);
         WriteDouble(slice[..8], point[0].X, le);
         WriteDouble(slice[8..], point[0].Y, le);
         offset += pointBytes;
      }
   }

   private static int ReadInt(ReadOnlySpan<byte> buf, ref int offset, bool le)
   {
      if (offset < 0 || buf.Length - offset < 4)
         throw new InvalidDataException("Truncated WKB count.");

      var val = le ? BinaryPrimitives.ReadInt32LittleEndian(buf.Slice(offset, 4)) : BinaryPrimitives.ReadInt32BigEndian(buf.Slice(offset, 4));
      offset += 4;
      if (val < 0 || val > buf.Length - offset)
         throw new InvalidDataException("Invalid WKB count.");

      return val;
   }

   private static void UpdateBounds(Point2D p, ref double minX, ref double minY, ref double maxX, ref double maxY)
   {
      if (p.X < minX)
         minX = p.X;
      if (p.Y < minY)
         minY = p.Y;
      if (p.X > maxX)
         maxX = p.X;
      if (p.Y > maxY)
         maxY = p.Y;
   }
}
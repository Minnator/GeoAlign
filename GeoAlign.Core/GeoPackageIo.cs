using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GeoAlign.Core;

public static unsafe partial class GeoPackageIo
{
    private const string SQLITE_LIB = "sqlite3";
    private const int SQLITE_OK = 0;
    private const int SQLITE_ROW = 100;
    
    static GeoPackageIo()
    {
        NativeLibrary.SetDllImportResolver(typeof(GeoPackageIo).Assembly, ResolveSqlite);
    }

    private static nint ResolveSqlite(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != SQLITE_LIB)
            return nint.Zero;

        ReadOnlySpan<string> candidates = OperatingSystem.IsWindows()
                                              ? ["sqlite3.dll"]
                                              : OperatingSystem.IsMacOS()
                                                  ? ["libsqlite3.dylib"]
                                                  : ["libsqlite3.so.0", "libsqlite3.so"];

        foreach (var candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
                return handle;
        }

        return nint.Zero;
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
        if (SqliteOpen(gpkgPath, out var db) != SQLITE_OK)
            throw new InvalidOperationException("Failed to open GeoPackage.");

        try
        {
            var layers = ReadGeometryLayers(db);
            foreach (var (table, col) in layers)
            {
                var sql = $"SELECT rowid, \"{col}\" FROM \"{table}\" WHERE \"{col}\" IS NOT NULL";
                if (SqlitePrepare(db, sql, -1, out var stmt, null) != SQLITE_OK)
                    continue;

                try
                {
                    while (SqliteStep(stmt) == SQLITE_ROW)
                    {
                        var rowId = SqliteColumnInt64(stmt, 0);
                        var blobPtr = SqliteColumnBlob(stmt, 1);
                        var blobLen = SqliteColumnBytes(stmt, 1);
                        if (blobPtr == null || blobLen < 29) continue;

                        var span = new ReadOnlySpan<byte>(blobPtr, blobLen);
                        if (TryReadGpkgPoint(span, out var pt))
                            points.Add(new NamedPoint($"GPKG_{rowId}", pt));
                    }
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

    public static void TransformFile(string inputPath, string outputPath, PointTransformAction transform)
    {
        File.Copy(inputPath, outputPath, overwrite: true);

        if (SqliteOpen(outputPath, out var db) != SQLITE_OK)
            throw new InvalidOperationException("Failed to open output GeoPackage.");

        try
        {
            var layers = ReadGeometryLayers(db);
            SqliteExec(db, "BEGIN TRANSACTION;", null, null, null);

            foreach (var (table, col) in layers)
            {
                var rows = new List<(long RowId, byte[] Blob)>();
                var selectSql = $"SELECT rowid, \"{col}\" FROM \"{table}\" WHERE \"{col}\" IS NOT NULL";

                if (SqlitePrepare(db, selectSql, -1, out var selectStmt, null) == SQLITE_OK)
                {
                    try
                    {
                        while (SqliteStep(selectStmt) == SQLITE_ROW)
                        {
                            var rowId = SqliteColumnInt64(selectStmt, 0);
                            var blobPtr = SqliteColumnBlob(selectStmt, 1);
                            var blobLen = SqliteColumnBytes(selectStmt, 1);
                            if (blobPtr == null || blobLen < 8) continue;

                            var copy = new ReadOnlySpan<byte>(blobPtr, blobLen).ToArray();
                            TransformGpkgBlob(copy, transform);
                            rows.Add((rowId, copy));
                        }
                    }
                    finally
                    {
                        SqliteFinalize(selectStmt);
                    }
                }

                var updateSql = $"UPDATE \"{table}\" SET \"{col}\" = ?1 WHERE rowid = ?2";
                if (SqlitePrepare(db, updateSql, -1, out var updateStmt, null) == SQLITE_OK)
                {
                    try
                    {
                        foreach (var (rowId, blob) in rows)
                        {
                            fixed (byte* ptr = blob)
                            {
                                SqliteBindBlob(updateStmt, 1, ptr, blob.Length, null);
                                SqliteBindInt64(updateStmt, 2, rowId);
                                SqliteStep(updateStmt);
                                SqliteReset(updateStmt);
                            }
                        }
                    }
                    finally
                    {
                        SqliteFinalize(updateStmt);
                    }
                }
            }

            SqliteExec(db, "COMMIT;", null, null, null);
        }
        finally
        {
            SqliteClose(db);
        }
    }

    private static List<(string Table, string Column)> ReadGeometryLayers(void* db)
    {
        var layers = new List<(string, string)>();
        const string sql = "SELECT table_name, column_name FROM gpkg_geometry_columns";

        if (SqlitePrepare(db, sql, -1, out var stmt, null) != SQLITE_OK)
            return layers;

        try
        {
            while (SqliteStep(stmt) == SQLITE_ROW)
            {
                var table = ReadUtf8String(SqliteColumnText(stmt, 0));
                var col = ReadUtf8String(SqliteColumnText(stmt, 1));
                if (table.Length > 0 && col.Length > 0)
                    layers.Add((table, col));
            }
        }
        finally
        {
            SqliteFinalize(stmt);
        }

        return layers;
    }

    private static string ReadUtf8String(byte* ptr) =>
        ptr == null ? string.Empty : Marshal.PtrToStringUTF8((nint)ptr) ?? string.Empty;

    private static int GetGpkgHeaderLength(ReadOnlySpan<byte> blob, out bool littleEndian, out int envelopeBytes)
    {
        littleEndian = (blob[3] & 1) == 1;
        var envCode = (blob[3] >> 1) & 0x07;
        envelopeBytes = envCode switch
        {
            1 => 32,
            2 or 3 => 48,
            4 => 64,
            _ => 0
        };
        return 8 + envelopeBytes;
    }

    private static bool TryReadGpkgPoint(ReadOnlySpan<byte> blob, out Point2D pt)
    {
        pt = default;
        if (blob[0] != (byte)'G' || blob[1] != (byte)'P')
            return false;

        var offset = GetGpkgHeaderLength(blob, out _, out _);
        if (offset + 21 > blob.Length) return false;

        var wkb = blob[offset..];
        var le = wkb[0] == 1;
        var type = (le ? BinaryPrimitives.ReadUInt32LittleEndian(wkb[1..5]) : BinaryPrimitives.ReadUInt32BigEndian(wkb[1..5])) % 1000;
        if (type != 1) return false;

        var x = le ? BinaryPrimitives.ReadDoubleLittleEndian(wkb[5..13]) : BinaryPrimitives.ReadDoubleBigEndian(wkb[5..13]);
        var y = le ? BinaryPrimitives.ReadDoubleLittleEndian(wkb[13..21]) : BinaryPrimitives.ReadDoubleBigEndian(wkb[13..21]);
        pt = new Point2D(x, y);
        return true;
    }

    private static void TransformGpkgBlob(Span<byte> blob, PointTransformAction transform)
    {
        if (blob.Length < 8 || blob[0] != (byte)'G' || blob[1] != (byte)'P')
            return;

        var offset = GetGpkgHeaderLength(blob, out var headerLe, out var envBytes);
        if (offset >= blob.Length) return;

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

        TransformWkb(blob, ref offset, transform, ref minX, ref minY, ref maxX, ref maxY);

        if (envBytes >= 32 && !double.IsInfinity(minX))
        {
            var env = blob.Slice(8, 32);
            if (headerLe)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(env[..8], minX);
                BinaryPrimitives.WriteDoubleLittleEndian(env.Slice(8, 8), maxX);
                BinaryPrimitives.WriteDoubleLittleEndian(env.Slice(16, 8), minY);
                BinaryPrimitives.WriteDoubleLittleEndian(env.Slice(24, 8), maxY);
            }
            else
            {
                BinaryPrimitives.WriteDoubleBigEndian(env[..8], minX);
                BinaryPrimitives.WriteDoubleBigEndian(env.Slice(8, 8), maxX);
                BinaryPrimitives.WriteDoubleBigEndian(env.Slice(16, 8), minY);
                BinaryPrimitives.WriteDoubleBigEndian(env.Slice(24, 8), maxY);
            }
        }
    }

    private static void TransformWkb(
        Span<byte> buf,
        ref int offset,
        PointTransformAction transform,
        ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        if (offset + 5 > buf.Length) return;

        var le = buf[offset++] == 1;
        var rawType = le ? BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(offset, 4)) : BinaryPrimitives.ReadUInt32BigEndian(buf.Slice(offset, 4));
        offset += 4;

        var baseType = rawType % 1000;
        var dimCode = rawType / 1000;
        var pointBytes = dimCode switch { 1 or 2 => 24, 3 => 32, _ => 16 };

        switch (baseType)
        {
            case 1: // Point
                TransformPointSequence(buf, ref offset, 1, pointBytes, le, transform, ref minX, ref minY, ref maxX, ref maxY);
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
                    TransformWkb(buf, ref offset, transform, ref minX, ref minY, ref maxX, ref maxY);
                break;
            }
        }
    }

    private static void TransformPointSequence(
        Span<byte> buf,
        ref int offset,
        int count,
        int pointBytes,
        bool le,
        PointTransformAction transform,
        ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        if (le && pointBytes == 16 && offset + (count * 16) <= buf.Length)
        {
            var pts = MemoryMarshal.Cast<byte, Point2D>(buf.Slice(offset, count * 16));
            transform(pts);
            foreach (var p in pts)
                UpdateBounds(p, ref minX, ref minY, ref maxX, ref maxY);

            offset += count * 16;
            return;
        }

        for (var i = 0; i < count && offset + pointBytes <= buf.Length; i++)
        {
            var slice = buf.Slice(offset, 16);
            var x = le ? BinaryPrimitives.ReadDoubleLittleEndian(slice[..8]) : BinaryPrimitives.ReadDoubleBigEndian(slice[..8]);
            var y = le ? BinaryPrimitives.ReadDoubleLittleEndian(slice.Slice(8, 8)) : BinaryPrimitives.ReadDoubleBigEndian(slice.Slice(8, 8));

            Span<Point2D> pt = [new(x, y)];
            transform(pt);
            UpdateBounds(pt[0], ref minX, ref minY, ref maxX, ref maxY);

            if (le)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(slice[..8], pt[0].X);
                BinaryPrimitives.WriteDoubleLittleEndian(slice.Slice(8, 8), pt[0].Y);
            }
            else
            {
                BinaryPrimitives.WriteDoubleBigEndian(slice[..8], pt[0].X);
                BinaryPrimitives.WriteDoubleBigEndian(slice.Slice(8, 8), pt[0].Y);
            }

            offset += pointBytes;
        }
    }

    private static int ReadInt(ReadOnlySpan<byte> buf, ref int offset, bool le)
    {
        var val = le ? BinaryPrimitives.ReadInt32LittleEndian(buf.Slice(offset, 4)) : BinaryPrimitives.ReadInt32BigEndian(buf.Slice(offset, 4));
        offset += 4;
        return val;
    }

    private static void UpdateBounds(Point2D p, ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        if (p.X < minX) minX = p.X;
        if (p.Y < minY) minY = p.Y;
        if (p.X > maxX) maxX = p.X;
        if (p.Y > maxY) maxY = p.Y;
    }
}
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using GeoAlign.Core;

namespace GeoAlign;

public static class ShapefileIo
{
    public static List<NamedPoint> ReadPointRecords(string shpPath)
    {
        var data = File.ReadAllBytes(shpPath);
        ValidateHeader(data);

        var points = new List<NamedPoint>();
        var offset = 100;

        while (offset < data.Length)
        {
            if (data.Length - offset < 8) throw new InvalidDataException("Incomplete shapefile record header.");
            var recordNum = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));
            var contentWords = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset + 4, 4));
            if (contentWords < 2 || contentWords > (data.Length - offset - 8) / 2)
                throw new InvalidDataException("Invalid shapefile record length.");
            var contentBytes = contentWords * 2;
            offset += 8;
            var shapeType = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
            if (shapeType is 1 or 11 or 21)
            {
                if (contentBytes < 20) throw new InvalidDataException("Truncated shapefile point.");
                var point = new Point2D(BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(offset + 4, 8)),
                    BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(offset + 12, 8)));
                CoordinateUnit.Validate(point, null, "Shapefile point");
                points.Add(new NamedPoint($"SHP_{recordNum}", point));
            }
            offset += contentBytes;
        }

        return points;
    }

    public static void TransformFile(
        string inputShpPath,
        string outputShpPath,
        PointTransformAction transform,
        string? targetCrs = null,
        string? dataDir = null,
        string? sourceCrs = null)
    {
        if (string.Equals(Path.GetFullPath(inputShpPath), Path.GetFullPath(outputShpPath),
            StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Choose a different output shapefile.");
        }

        // For now require a fresh output basename: existing indexes and sidecars
        // may otherwise describe the previous dataset.
        var outputStem = Path.GetFileNameWithoutExtension(outputShpPath);
        var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputShpPath))!;
        if (Directory.EnumerateFiles(outputDirectory).Any(file =>
            IsShapefileComponent(Path.GetFileName(file), outputStem)))
        {
            throw new IOException("Choose a new shapefile name to avoid stale sidecar files.");
        }

        if (sourceCrs is not null)
            ValidateSourceCrs(inputShpPath, sourceCrs, dataDir);
        var targetWkt = targetCrs is null ? null : CrsMetadata.GetEsriWkt(targetCrs, dataDir);
        var data = File.ReadAllBytes(inputShpPath);
        ValidateHeader(data);

        double fileMinX = double.PositiveInfinity, fileMinY = double.PositiveInfinity;
        double fileMaxX = double.NegativeInfinity, fileMaxY = double.NegativeInfinity;

        var indexEntries = new List<(int OffsetWords, int ContentWords)>();
        var offset = 100;
        while (offset < data.Length)
        {
            if (data.Length - offset < 8)
                throw new InvalidDataException("Incomplete shapefile record header.");

            var contentWords = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset + 4, 4));
            if (contentWords < 2 || contentWords > (data.Length - offset - 8) / 2)
                throw new InvalidDataException("Invalid shapefile record length.");

            indexEntries.Add((offset / 2, contentWords));
            var contentBytes = contentWords * 2;
            offset += 8;

            var record = data.AsSpan(offset, contentBytes);
            var shapeType = BinaryPrimitives.ReadInt32LittleEndian(record[..4]);

            switch (shapeType)
            {
                case 0:
                    break;

                case 1 or 11 or 21: // Point, PointZ, PointM
                {
                    var pts = MemoryMarshal.Cast<byte, Point2D>(record.Slice(4, 16));
                    transform(pts);
                    ExpandBounds(pts, ref fileMinX, ref fileMinY, ref fileMaxX, ref fileMaxY);
                    break;
                }

                case 8 or 18 or 28: // MultiPoint, MultiPointZ, MultiPointM
                {
                    var numPoints = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(36, 4));
                    if (numPoints < 0 || numPoints > (record.Length - 40) / 16)
                        throw new InvalidDataException("Invalid multipoint record.");
                    var pts = MemoryMarshal.Cast<byte, Point2D>(record.Slice(40, numPoints * 16));
                    transform(pts);
                    UpdateBox(record.Slice(4, 32), pts, ref fileMinX, ref fileMinY, ref fileMaxX, ref fileMaxY);
                    break;
                }

                case 3 or 5 or 13 or 15 or 23 or 25: // PolyLine / Polygon (+ Z/M)
                {
                    var numParts = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(36, 4));
                    var numPoints = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(40, 4));
                    if (numParts < 0 || numParts > (record.Length - 44) / 4)
                        throw new InvalidDataException("Invalid part count.");
                    var pointsOffset = 44 + (numParts * 4);
                    if (numPoints < 0 || numPoints > (record.Length - pointsOffset) / 16)
                        throw new InvalidDataException("Invalid point count.");
                    var pts = MemoryMarshal.Cast<byte, Point2D>(record.Slice(pointsOffset, numPoints * 16));
                    transform(pts);
                    UpdateBox(record.Slice(4, 32), pts, ref fileMinX, ref fileMinY, ref fileMaxX, ref fileMaxY);
                    break;
                }

                default:
                    throw new NotSupportedException($"Unsupported shapefile shape type: {shapeType}.");
            }

            offset += contentBytes;
        }

        if (!double.IsInfinity(fileMinX))
            WriteBox(data.AsSpan(36, 32), fileMinX, fileMinY, fileMaxX, fileMaxY);
        else
            WriteBox(data.AsSpan(36, 32), 0, 0, 0, 0);

        // XY coordinates change but the record lengths do not. Rebuild the index
        // from the actual records and reuse the updated main header.
        var index = new byte[checked(100 + indexEntries.Count * 8)];
        data.AsSpan(0, 100).CopyTo(index);
        BinaryPrimitives.WriteInt32BigEndian(index.AsSpan(24, 4), index.Length / 2);
        for (var i = 0; i < indexEntries.Count; i++)
        {
            var entry = indexEntries[i];
            BinaryPrimitives.WriteInt32BigEndian(index.AsSpan(100 + i * 8, 4), entry.OffsetWords);
            BinaryPrimitives.WriteInt32BigEndian(index.AsSpan(104 + i * 8, 4), entry.ContentWords);
        }

        // Write only after successful transformation. Remove files created by
        // this export if an I/O failure leaves an incomplete dataset.
        var created = new List<string>();
        try
        {
            WriteNewFile(outputShpPath, data, created);
            WriteNewFile(Path.ChangeExtension(outputShpPath, ".shx"), index, created);
            CopySidecarFiles(inputShpPath, outputShpPath, created);

            if (targetWkt is not null)
            {
                WriteNewFile(Path.ChangeExtension(outputShpPath, ".prj"),
                    System.Text.Encoding.UTF8.GetBytes(targetWkt), created);
            }
            else
            {
                CopySidecarFile(inputShpPath, outputShpPath, ".prj", created);
            }
        }
        catch
        {
            foreach (var file in created)
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    private static void ValidateHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 100 || BinaryPrimitives.ReadInt32BigEndian(data[..4]) != 9994 ||
            BinaryPrimitives.ReadInt32LittleEndian(data.Slice(28, 4)) != 1000 ||
            (data.Length & 1) != 0 || BinaryPrimitives.ReadInt32BigEndian(data.Slice(24, 4)) != data.Length / 2)
            throw new InvalidDataException("Invalid ESRI Shapefile header.");
    }

    private static void UpdateBox(
        Span<byte> boxSlice,
        ReadOnlySpan<Point2D> pts,
        ref double fileMinX, ref double fileMinY, ref double fileMaxX, ref double fileMaxY)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

        if (pts.IsEmpty)
        {
            WriteBox(boxSlice, 0, 0, 0, 0);
            return;
        }

        ExpandBounds(pts, ref minX, ref minY, ref maxX, ref maxY);
        WriteBox(boxSlice, minX, minY, maxX, maxY);

        if (minX < fileMinX) fileMinX = minX;
        if (minY < fileMinY) fileMinY = minY;
        if (maxX > fileMaxX) fileMaxX = maxX;
        if (maxY > fileMaxY) fileMaxY = maxY;
    }

    private static void ExpandBounds(
        ReadOnlySpan<Point2D> pts,
        ref double minX, ref double minY, ref double maxX, ref double maxY)
    {
        foreach (var pt in pts)
        {
            if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                throw new InvalidDataException("Invalid transformed coordinate.");
            if (pt.X < minX) minX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y > maxY) maxY = pt.Y;
        }
    }

    private static void WriteBox(Span<byte> box, double minX, double minY, double maxX, double maxY)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(box[..8], minX);
        BinaryPrimitives.WriteDoubleLittleEndian(box.Slice(8, 8), minY);
        BinaryPrimitives.WriteDoubleLittleEndian(box.Slice(16, 8), maxX);
        BinaryPrimitives.WriteDoubleLittleEndian(box.Slice(24, 8), maxY);
    }

    private static bool IsShapefileComponent(string fileName, string stem)
    {
        if (!fileName.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
            return false;

        return fileName[(stem.Length + 1)..].ToLowerInvariant() is
            "shp" or "shx" or "dbf" or "prj" or "cpg" or "sbn" or "sbx" or
            "qix" or "fix" or "shp.xml" or "ain" or "aih" or "atx" or "ixs" or "mxs";
    }

    private static void WriteNewFile(string path, byte[] bytes, List<string> created)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        created.Add(path);
        stream.Write(bytes);
    }

    private static void CopySidecarFiles(string inputShpPath, string outputShpPath, List<string> created)
    {
        CopySidecarFile(inputShpPath, outputShpPath, ".dbf", created);
        CopySidecarFile(inputShpPath, outputShpPath, ".cpg", created);
    }

    private static void CopySidecarFile(string inputShpPath, string outputShpPath, string extension, List<string> created)
    {
        var source = FindSidecarFile(inputShpPath, extension);
        if (source is null) return;

        using var input = File.OpenRead(source);
        var destination = Path.ChangeExtension(outputShpPath, extension);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
        created.Add(destination);
        input.CopyTo(output);
    }

    internal static string? FindSidecarFile(string shapefile, string extension)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(shapefile))!;
        var name = Path.GetFileName(Path.ChangeExtension(shapefile, extension));
        var matches = Directory.EnumerateFiles(directory)
            .Where(file => string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (matches.Length > 1) throw new IOException($"Ambiguous shapefile sidecar: {name}.");
        return matches.Length == 0 ? null : matches[0];
    }

    internal static void ValidateSourceCrs(string shapefile, string selectedCrs, string? dataDir)
    {
        var prj = FindSidecarFile(shapefile, ".prj");
        if (prj is not null && !CrsMetadata.AreEquivalent(File.ReadAllText(prj), selectedCrs, dataDir))
            throw new InvalidDataException("Selected CRS does not match the Shapefile CRS definition.");
    }
}

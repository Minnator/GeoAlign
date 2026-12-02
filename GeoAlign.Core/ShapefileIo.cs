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

        while (offset + 8 <= data.Length)
        {
            var recordNum = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));
            var contentWords = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset + 4, 4));
            var contentBytes = contentWords * 2;
            offset += 8;

            if (offset + contentBytes > data.Length)
                break;

            var shapeType = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
            if (shapeType is 1 or 11 or 21 && contentBytes >= 20)
            {
                var pt = MemoryMarshal.Read<Point2D>(data.AsSpan(offset + 4, 16));
                points.Add(new NamedPoint($"SHP_{recordNum}", pt));
            }

            offset += contentBytes;
        }

        return points;
    }

    public static void TransformFile(string inputShpPath, string outputShpPath, PointTransformAction transform)
    {
        var data = File.ReadAllBytes(inputShpPath);
        ValidateHeader(data);

        double fileMinX = double.PositiveInfinity, fileMinY = double.PositiveInfinity;
        double fileMaxX = double.NegativeInfinity, fileMaxY = double.NegativeInfinity;

        var offset = 100;
        while (offset + 8 <= data.Length)
        {
            var contentWords = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset + 4, 4));
            var contentBytes = contentWords * 2;
            offset += 8;

            if (offset + contentBytes > data.Length)
                break;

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
                    var pts = MemoryMarshal.Cast<byte, Point2D>(record.Slice(40, numPoints * 16));
                    transform(pts);
                    UpdateBox(record.Slice(4, 32), pts, ref fileMinX, ref fileMinY, ref fileMaxX, ref fileMaxY);
                    break;
                }

                case 3 or 5 or 13 or 15 or 23 or 25: // PolyLine / Polygon (+ Z/M)
                {
                    var numParts = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(36, 4));
                    var numPoints = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(40, 4));
                    var pointsOffset = 44 + (numParts * 4);
                    var pts = MemoryMarshal.Cast<byte, Point2D>(record.Slice(pointsOffset, numPoints * 16));
                    transform(pts);
                    UpdateBox(record.Slice(4, 32), pts, ref fileMinX, ref fileMinY, ref fileMaxX, ref fileMaxY);
                    break;
                }
            }

            offset += contentBytes;
        }

        if (!double.IsInfinity(fileMinX))
            WriteBox(data.AsSpan(36, 32), fileMinX, fileMinY, fileMaxX, fileMaxY);

        File.WriteAllBytes(outputShpPath, data);
        CopySidecarFiles(inputShpPath, outputShpPath);
    }

    private static void ValidateHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 100 || BinaryPrimitives.ReadInt32BigEndian(data[..4]) != 9994)
            throw new InvalidDataException("Invalid ESRI Shapefile header.");
    }

    private static void UpdateBox(
        Span<byte> boxSlice,
        ReadOnlySpan<Point2D> pts,
        ref double fileMinX, ref double fileMinY, ref double fileMaxX, ref double fileMaxY)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;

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

    private static void CopySidecarFiles(string inputShpPath, string outputShpPath)
    {
        ReadOnlySpan<string> extensions = [".shx", ".dbf", ".cpg"];
        foreach (var ext in extensions)
        {
            var src = Path.ChangeExtension(inputShpPath, ext);
            if (File.Exists(src))
                File.Copy(src, Path.ChangeExtension(outputShpPath, ext), overwrite: true);
        }
    }
}
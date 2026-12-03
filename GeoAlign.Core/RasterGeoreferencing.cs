#region

using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using MaxRev.Gdal.Core;
using OSGeo.GDAL;

// ReSharper disable CyclomaticComplexity

#endregion

namespace GeoAlign.Core;

public sealed record RasterInfo(string Path,
                                int Width,
                                int Height,
                                string? Wkt,
                                string? Epsg,
                                double[]? GeoTransform,
                                int BandCount,
                                bool HasColorTable,
                                string? BandType,
                                bool HasNoData,
                                bool HasAlpha,
                                bool IsRgbCandidate)
{
   public bool IsGeoreferenced => !string.IsNullOrWhiteSpace(Wkt) &&
                                  GeoTransform is { Length: 6 } g &&
                                  g.All(double.IsFinite) &&
                                  double.IsFinite(g[1] * g[5] - g[2] * g[4]) &&
                                  g[1] * g[5] - g[2] * g[4] != 0;

   // GDAL pixel/line convention: (0,0) is the upper left pixel CORNER.
   public Point2D ToMap(Point2D pixel)
   {
      if (!IsGeoreferenced)
         throw new InvalidOperationException("Reference needs a CRS and geotransform.");

      var g = GeoTransform!;
      return new(g[0] + pixel.X * g[1] + pixel.Y * g[2], g[3] + pixel.X * g[4] + pixel.Y * g[5]);
   }

   public Point2D FromMap(Point2D map)
   {
      if (!IsGeoreferenced)
         throw new InvalidOperationException("Raster needs a CRS and geotransform.");

      var g = GeoTransform!;
      var det = g[1] * g[5] - g[2] * g[4];
      var dx = map.X - g[0];
      var dy = map.Y - g[3];
      return new((g[5] * dx - g[2] * dy) / det, (-g[4] * dx + g[1] * dy) / det);
   }

   public bool Contains(Point2D pixel) => double.IsFinite(pixel.X) &&
                                          double.IsFinite(pixel.Y) &&
                                          pixel.X >= 0 &&
                                          pixel.Y >= 0 &&
                                          pixel.X < Width &&
                                          pixel.Y < Height;
}

public readonly record struct RasterWindow(int X, int Y, int Width, int Height);
public readonly record struct RasterControlPoint(Point2D SourcePixel, Point2D ReferencePixel);

public enum RasterModel
{
   Affine = 1,
   Polynomial2 = 2,
}

public sealed record RasterFit(RasterModel Model, double Rmse, IReadOnlyList<double> Residuals);

/// <summary>In-process GDAL backend powered by MaxRev.Gdal.Core NuGet packages.</summary>
public sealed class RasterGeoreferencing
{
   private static readonly object InitLock = new();
   private static readonly SemaphoreSlim GdalGate = new(1, 1);
   private static bool _initialized;

   private readonly string? _projData;

   public RasterGeoreferencing(string? projData = null, string? binDirectory = null)
   {
      _projData = projData;
      _ = binDirectory;
   }

   private static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
   private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

   private static void EnsureGdalInitialized()
   {
      lock (InitLock)
         if (_initialized)
            return;

      lock (InitLock)
      {
         if (_initialized)
            return;

         GdalBase.ConfigureAll();
         Gdal.SetConfigOption("PROJ_NETWORK", "OFF");
         _initialized = true;
      }
   }

   private static async Task<T> RunGdalAsync<T>(Func<T> action, CancellationToken token)
   {
      token.ThrowIfCancellationRequested();
      await GdalGate.WaitAsync(token);
      try
      {
         return await Task.Run(() =>
                               {
                                  token.ThrowIfCancellationRequested();
                                  EnsureGdalInitialized();
                                  return action();
                               },
                               token);
      }
      finally
      {
         GdalGate.Release();
      }
   }

   private static Task RunGdalAsync(Action action, CancellationToken token) => RunGdalAsync(() =>
                                                                                            {
                                                                                               action();
                                                                                               return true;
                                                                                            },
                                                                                            token);

   private static Dataset OpenReadOnly(string path) => Gdal.Open(path, Access.GA_ReadOnly) ??
                                                       throw new
                                                          InvalidDataException($"Cannot open raster '{Path.GetFileName(path)}': {Gdal.GetLastErrorMsg()}");

   // Kept for source compatibility with any integration tests.
   internal static ProcessStartInfo CreateStartInfo(string command, IEnumerable<string> args, string? binDirectory)
   {
      var executable = command + (OperatingSystem.IsWindows() ? ".exe" : "");
      var start = new ProcessStartInfo
      {
         FileName = string.IsNullOrWhiteSpace(binDirectory) ? executable : Path.Combine(binDirectory, executable),
         UseShellExecute = false,
         CreateNoWindow = true,
         RedirectStandardOutput = true,
         RedirectStandardError = true,
         RedirectStandardInput = true,
      };
      foreach (var arg in args)
         start.ArgumentList.Add(arg);
      start.Environment["LC_ALL"] = "C";
      start.Environment["PROJ_NETWORK"] = "OFF";
      return start;
   }

   public Task CheckToolsAsync(CancellationToken token = default)
   {
      token.ThrowIfCancellationRequested();
      EnsureGdalInitialized();
      return Task.CompletedTask;
   }

   public Task<RasterInfo> ReadAsync(string path, CancellationToken token = default)
   {
      path = Path.GetFullPath(path);
      if (!File.Exists(path) || Path.GetExtension(path).ToLowerInvariant() is not (".tif" or ".tiff" or ".vrt"))
         throw new InvalidDataException("Select a local TIFF/GeoTIFF file.");

      return RunGdalAsync(() =>
                          {
                             using var ds = OpenReadOnly(path);
                             return ReadDatasetInfo(path, ds);
                          },
                          token);
   }

   private RasterInfo ReadDatasetInfo(string path, Dataset ds)
   {
      var width = ds.RasterXSize;
      var height = ds.RasterYSize;
      if (width <= 0 || height <= 0)
         throw new InvalidDataException("Invalid raster dimensions.");

      var bandCount = ds.RasterCount;
      if (bandCount <= 0)
         throw new InvalidDataException("Raster has no bands.");

      var rawWkt = ds.GetProjectionRef();
      var wkt = string.IsNullOrWhiteSpace(rawWkt) ? null : rawWkt;

      double[]? gt = null;
      try
      {
         var gtArr = new double[6];
         ds.GetGeoTransform(gtArr);
         var isUnreferencedDefault = gtArr[0] == 0 &&
                                     Math.Abs(gtArr[1] - 1) < 0.0001f &&
                                     gtArr[2] == 0 &&
                                     gtArr[3] == 0 &&
                                     gtArr[4] == 0 &&
                                     Math.Abs(gtArr[5] + 1) < 0.0001f;
         if (!isUnreferencedDefault)
            gt = gtArr;
      }
      catch
      {
         gt = null;
      }

      using var band1 = ds.GetRasterBand(1);
      var type = Gdal.GetDataTypeName(band1.DataType);
      var hasColorTable = band1.GetColorTable() is not null;

      var allNoData = true;
      var hasAlpha = false;
      var interps = new ColorInterp[bandCount];
      for (var i = 1; i <= bandCount; i++)
      {
         using var b = i == 1 ? band1 : ds.GetRasterBand(i);
         b.GetNoDataValue(out _, out var hasNd);
         if (hasNd == 0)
            allNoData = false;
         var ci = b.GetColorInterpretation();
         interps[i - 1] = ci;
         if (ci == ColorInterp.GCI_AlphaBand)
            hasAlpha = true;
      }

      var isRgbCandidate = bandCount == 3 &&
                           (interps[0] == ColorInterp.GCI_RedBand ||
                            (interps[0] == ColorInterp.GCI_GrayIndex &&
                             interps[1] == ColorInterp.GCI_Undefined &&
                             interps[2] == ColorInterp.GCI_Undefined));

      var epsg = wkt is null ? null : CrsMetadata.IdentifyEpsg(wkt, _projData);
      return new(path,
                 width,
                 height,
                 wkt,
                 epsg,
                 gt,
                 bandCount,
                 hasColorTable,
                 type,
                 allNoData,
                 hasAlpha,
                 isRgbCandidate);
   }

   // ArcGIS .clr sidecar maps integer class values to RGB; don't stretch these categories.
   public static (byte R, byte G, byte B)[]? ReadExternalPalette(string rasterPath)
   {
      var path = File.Exists(rasterPath + ".clr") ? rasterPath + ".clr" : Path.ChangeExtension(rasterPath, ".clr");
      if (!File.Exists(path))
         return null;

      var palette = Enumerable.Range(0, 256).Select(i => ((byte)i, (byte)i, (byte)i)).ToArray();
      var count = 0;
      foreach (var line in File.ReadLines(path))
      {
         var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
         if (p.Length == 0 || p[0].StartsWith('#'))
            continue;

         if (p.Length != 4 ||
             !byte.TryParse(p[0], out var i) ||
             !byte.TryParse(p[1], out var r) ||
             !byte.TryParse(p[2], out var g) ||
             !byte.TryParse(p[3], out var b))
            throw new InvalidDataException("Unsupported .clr palette (expected 8-bit class and RGB values).");

         palette[i] = (r, g, b);
         count++;
      }

      return count == 0 ? null : palette;
   }

   public async Task<string?> PrepareColorTableVrtAsync(RasterInfo raster, string directory, CancellationToken token = default)
   {
      if (raster.BandCount != 1 || raster.HasColorTable)
         return null;

      var palette = ReadExternalPalette(raster.Path);
      if (palette is null)
         return null;

      Directory.CreateDirectory(directory);
      var vrt = Path.Combine(directory, $"pal-{Guid.NewGuid():N}.vrt");
      await RunGdalAsync(() =>
                         {
                            using var src = OpenReadOnly(raster.Path);
                            using var outDs = Gdal.wrapper_GDALTranslate(vrt,
                                                                         src,
                                                                         new(["-q", "-of", "VRT", "-ot", "Byte", "-a_nodata", "none", "-b", "1"]),
                                                                         null,
                                                                         null) ??
                                              throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                         },
                         token);
      InjectPalette(vrt, palette);
      return vrt;
   }

   private static void InjectPalette(string vrtPath, (byte R, byte G, byte B)[] palette)
   {
      var xml = XDocument.Load(vrtPath);
      var band = xml.Root!.Element("VRTRasterBand")!;
      band.Element("ColorInterp")?.Remove();
      band.Element("ColorTable")?.Remove();
      band.AddFirst(new XElement("ColorInterp", "Palette"),
                    new XElement("ColorTable",
                                 palette.Select(c =>
                                                   new XElement("Entry",
                                                                new XAttribute("c1", c.R),
                                                                new XAttribute("c2", c.G),
                                                                new XAttribute("c3", c.B),
                                                                new XAttribute("c4", 255)))));
      xml.Save(vrtPath);
   }

   public Task<byte[]> PreviewAsync(RasterInfo raster,
                                    RasterWindow region,
                                    int maxSize = 1600,
                                    CancellationToken token = default) => PreviewFastAsync(raster, region, maxSize, null, token);

   public async Task<byte[]> PreviewFastAsync(RasterInfo raster,
                                              RasterWindow region,
                                              int maxSize,
                                              string? paletteVrtPath,
                                              CancellationToken token = default)
   {
      if (maxSize is < 64 or > 4096 ||
          region.Width <= 0 ||
          region.Height <= 0 ||
          region.X < 0 ||
          region.Y < 0 ||
          (long)region.X + region.Width > raster.Width ||
          (long)region.Y + region.Height > raster.Height)
         throw new ArgumentOutOfRangeException(nameof(region));

      using var temp = new TemporaryDirectory();
      var png = Path.Combine(temp.Path, "preview.png");
      var scale = Math.Min(1.0, maxSize / (double)Math.Max(region.Width, region.Height));
      var sizeX = Math.Max(1, (int)Math.Round(region.Width * scale));
      var sizeY = Math.Max(1, (int)Math.Round(region.Height * scale));
      var args = new List<string>
      {
         "-q",
         "-srcwin",
         N(region.X),
         N(region.Y),
         N(region.Width),
         N(region.Height),
         "-outsize",
         N(sizeX),
         N(sizeY),
         "-r",
         "nearest",
         "-ot",
         "Byte",
         "-a_nodata",
         "none",
         "-mask",
         "none",
      };

      if (paletteVrtPath is not null && File.Exists(paletteVrtPath))
      {
         args.AddRange(["-of", "PNG", "-co", "ZLEVEL=1", "-expand", "rgb"]);
         await RunGdalAsync(() =>
                            {
                               using var src = OpenReadOnly(paletteVrtPath);
                               using var outDs = Gdal.wrapper_GDALTranslate(png, src, new(args.ToArray()), null, null) ??
                                                 throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                            },
                            token);
         return await File.ReadAllBytesAsync(png, token);
      }

      var palette = raster.BandCount == 1 && !raster.HasColorTable ? ReadExternalPalette(raster.Path) : null;
      if (palette is not null)
      {
         var vrt = Path.Combine(temp.Path, "palette.vrt");
         args.AddRange(["-of", "VRT", "-b", "1"]);
         await RunGdalAsync(() =>
                            {
                               using var src = OpenReadOnly(raster.Path);
                               using var vrtDs = Gdal.wrapper_GDALTranslate(vrt, src, new(args.ToArray()), null, null) ??
                                                 throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                            },
                            token);
         InjectPalette(vrt, palette);
         await RunGdalAsync(() =>
                            {
                               using var vrtSrc = OpenReadOnly(vrt);
                               using var pngDs = Gdal.wrapper_GDALTranslate(png,
                                                                            vrtSrc,
                                                                            new(["-q", "-of", "PNG", "-co", "ZLEVEL=1", "-expand", "rgb"]),
                                                                            null,
                                                                            null) ??
                                                 throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                            },
                            token);
      }
      else
      {
         if (raster.HasColorTable)
            args.AddRange(["-b", "1", "-expand", "rgb"]);
         else if (raster.BandCount >= 3)
            args.AddRange(["-b", "1", "-b", "2", "-b", "3", "-colorinterp", "red,green,blue"]);
         else
            args.AddRange(["-b", "1"]);
         args.AddRange(["-of", "PNG", "-co", "ZLEVEL=1"]);
         await RunGdalAsync(() =>
                            {
                               using var src = OpenReadOnly(raster.Path);
                               using var outDs = Gdal.wrapper_GDALTranslate(png, src, new(args.ToArray()), null, null) ??
                                                 throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                            },
                            token);
      }

      return await File.ReadAllBytesAsync(png, token);
   }

   public static void ValidateControlPoints(RasterInfo source, RasterInfo reference, IReadOnlyList<RasterControlPoint> points, RasterModel model)
   {
      if (!Enum.IsDefined(model))
         throw new ArgumentOutOfRangeException(nameof(model));
      if (!reference.IsGeoreferenced)
         throw new InvalidDataException("Reference needs a valid CRS and geotransform.");

      var minimum = model == RasterModel.Affine ? 5 : 7;
      if (points.Count < minimum || points.Count > 128)
         throw new InvalidDataException($"Use {minimum} to 128 control points.");

      var src = new HashSet<Point2D>();
      var dst = new HashSet<Point2D>();
      foreach (var p in points)
      {
         if (!source.Contains(p.SourcePixel) || !reference.Contains(p.ReferencePixel))
            throw new InvalidDataException("Control point is outside its raster.");
         if (!src.Add(p.SourcePixel) || !dst.Add(p.ReferencePixel))
            throw new InvalidDataException("Duplicate control point positions.");
      }

      CheckRank(points.Select(p => p.SourcePixel).ToArray(), model);
      CheckRank(points.Select(p => p.ReferencePixel).ToArray(), model);
   }

   private static void CheckRank(Point2D[] p, RasterModel model)
   {
      var cx = p.Average(v => v.X);
      var cy = p.Average(v => v.Y);
      var s = p.Max(v => Math.Max(Math.Abs(v.X - cx), Math.Abs(v.Y - cy)));
      if (!(s > 0))
         throw new InvalidDataException("Degenerate control point positions.");

      var k = model == RasterModel.Affine ? 3 : 6;
      var columns = Enumerable.Range(0, k).Select(_ => new double[p.Length]).ToArray();
      for (var i = 0; i < p.Length; i++)
      {
         var x = (p[i].X - cx) / s;
         var y = (p[i].Y - cy) / s;
         columns[0][i] = 1;
         columns[1][i] = x;
         columns[2][i] = y;
         if (k == 6)
         {
            columns[3][i] = x * x;
            columns[4][i] = x * y;
            columns[5][i] = y * y;
         }
      }

      for (var j = 0; j < k; j++)
      {
         var a = columns[j];
         for (var pass = 0; pass < 2; pass++)
            for (var l = 0; l < j; l++)
            {
               var b = columns[l];
               double dot = 0;
               for (var i = 0; i < a.Length; i++)
                  dot += a[i] * b[i];
               for (var i = 0; i < a.Length; i++)
                  a[i] -= dot * b[i];
            }

         var norm = Math.Sqrt(a.Sum(v => v * v));
         if (norm < 1e-8 * Math.Sqrt(p.Length))
            throw new InvalidDataException("Control points are poorly distributed; use points across the entire map.");

         for (var i = 0; i < a.Length; i++)
            a[i] /= norm;
      }
   }

   private async Task<string> CreateGcpVrtAsync(RasterInfo source,
                                                RasterInfo reference,
                                                IReadOnlyList<RasterControlPoint> points,
                                                RasterModel model,
                                                string directory,
                                                CancellationToken token)
   {
      ValidateControlPoints(source, reference, points, model);
      var unit = CrsMetadata.GetCoordinateUnit(reference.Wkt, _projData) ?? throw new InvalidDataException("Reference CRS unit unknown.");
      var srs = Path.Combine(directory, "reference.prj");
      await File.WriteAllTextAsync(srs, reference.Wkt!, token);
      var vrt = Path.Combine(directory, "gcps.vrt");
      var args = new List<string>
      {
         "-q",
         "-of",
         "VRT",
         "-a_srs",
         srs,
      };
      if (source.IsRgbCandidate)
         args.AddRange(["-colorinterp", "red,green,blue"]);
      foreach (var p in points)
      {
         var map = reference.ToMap(p.ReferencePixel);
         CoordinateUnit.Validate(map, unit, "Reference");
         args.AddRange(["-gcp", N(p.SourcePixel.X), N(p.SourcePixel.Y), N(map.X), N(map.Y)]);
      }

      await RunGdalAsync(() =>
                         {
                            using var src = OpenReadOnly(source.Path);
                            using var vrtDs = Gdal.wrapper_GDALTranslate(vrt, src, new(args.ToArray()), null, null) ??
                                              throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                         },
                         token);
      return vrt;
   }

   public async Task<RasterFit> FitAsync(RasterInfo source,
                                         RasterInfo reference,
                                         IReadOnlyList<RasterControlPoint> points,
                                         RasterModel model,
                                         CancellationToken token = default)
   {
      using var temp = new TemporaryDirectory();
      var vrt = await CreateGcpVrtAsync(source, reference, points, model, temp.Path, token);
      var residuals = await RunGdalAsync(() =>
                                         {
                                            using var vrtDs = OpenReadOnly(vrt);
                                            using var transformer = new Transformer(vrtDs,
                                                                                    null,
                                                                                    ["SRC_METHOD=GCP_POLYNOMIAL", $"MAX_GCP_ORDER={N((int)model)}"]);
                                            var res = new double[points.Count];
                                            for (var i = 0; i < points.Count; i++)
                                            {
                                               var pt = new[] { points[i].SourcePixel.X, points[i].SourcePixel.Y, 0.0 };
                                               if (transformer.TransformPoint(0, pt) == 0)
                                                  throw new InvalidOperationException("GDAL could not transform a control point.");

                                               var map = reference.ToMap(points[i].ReferencePixel);
                                               res[i] = double.Hypot(pt[0] - map.X, pt[1] - map.Y);
                                               if (!double.IsFinite(res[i]))
                                                  throw new InvalidOperationException("Non-finite control point residual.");
                                            }

                                            return res;
                                         },
                                         token);

      var max = residuals.Max();
      var rmse = max == 0 ? 0 : max * Math.Sqrt(residuals.Average(v => v / max * (v / max)));
      if (!double.IsFinite(rmse))
         throw new InvalidOperationException("Invalid RMSE.");

      return new(model, rmse, Array.AsReadOnly(residuals));
   }

   public async Task ExportAsync(RasterInfo source,
                                 string output,
                                 string targetCrs,
                                 RasterInfo? reference = null,
                                 IReadOnlyList<RasterControlPoint>? points = null,
                                 RasterModel model = RasterModel.Affine,
                                 CancellationToken token = default)
   {
      output = Path.GetFullPath(output);
      if (Path.GetExtension(output).ToLowerInvariant() is not (".tif" or ".tiff"))
         throw new InvalidDataException("Output must be TIFF.");
      if (File.Exists(output) ||
          File.Exists(output + ".aux.xml") ||
          File.Exists(output + ".ovr") ||
          File.Exists(output + ".clr") ||
          File.Exists(Path.ChangeExtension(output, ".tfw")))
         throw new IOException("Output or its sidecar already exists. Choose a new name.");
      if (string.IsNullOrWhiteSpace(targetCrs))
         throw new InvalidDataException("Target CRS is required.");
      if (CrsMetadata.GetCoordinateUnit(targetCrs, _projData) is null)
         throw new InvalidDataException("Unsupported target CRS.");
      if (reference is null && !source.IsGeoreferenced)
         throw new InvalidDataException("Reprojection needs a georeferenced source raster.");

      if (reference is null)
         _ = CrsMetadata.GetCoordinateUnit(source.Wkt, _projData);
      if (source.BandCount == 1 && !source.HasColorTable && ReadExternalPalette(source.Path) is not null)
      {
         throw new
            NotSupportedException("Exporting a raster with an external .clr palette is not supported; convert its palette to an embedded color table first. It can still be used as reference.");
      }

      using var temp = new TemporaryDirectory(Path.GetDirectoryName(output));
      var input = source.Path;
      var args = new List<string>
      {
         "-q",
         "-of",
         "VRT",
         "-r",
         "near",
         "-et",
         "0",
         "-t_srs",
         targetCrs,
         "-ovr",
         "NONE",
      };
      if (reference is not null)
      {
         input = await CreateGcpVrtAsync(source, reference, points ?? throw new ArgumentNullException(nameof(points)), model, temp.Path, token);
         args.AddRange(["-order", N((int)model), "-to", "SRC_METHOD=GCP_POLYNOMIAL"]);
      }

      if (!source.HasNoData && !source.HasAlpha)
         args.Add("-dstalpha");

      var warped = Path.Combine(temp.Path, "warped.vrt");
      await RunGdalAsync(() =>
                         {
                            using var src = OpenReadOnly(input);
                            using var warpedDs = Gdal.Warp(warped, [src], new(args.ToArray()), null, null) ??
                                                 throw new InvalidOperationException($"GDALWarp failed: {Gdal.GetLastErrorMsg()}");
                         },
                         token);

      var info = await ReadAsync(warped, token);
      if (!info.IsGeoreferenced || (long)info.Width * info.Height > 200_000_000L || (long)info.Width * info.Height * info.BandCount > 400_000_000L)
         throw new InvalidDataException("Invalid or oversized output grid; check control points and CRS.");

      var file = Path.Combine(temp.Path, "result.tif");
      await RunGdalAsync(() =>
                         {
                            using var warpedSrc = OpenReadOnly(warped);
                            using var outDs = Gdal.wrapper_GDALTranslate(file,
                                                                         warpedSrc,
                                                                         new([
                                                                            "-q", "-of", "GTiff", "-co", "TILED=YES", "-co", "COMPRESS=DEFLATE", "-co",
                                                                            "BIGTIFF=IF_SAFER",
                                                                         ]),
                                                                         null,
                                                                         null) ??
                                              throw new InvalidOperationException($"GDALTranslate failed: {Gdal.GetLastErrorMsg()}");
                         },
                         token);

      var final = await ReadAsync(file, token);
      if (!final.IsGeoreferenced ||
          final.Width != info.Width ||
          final.Height != info.Height ||
          final.BandCount != info.BandCount ||
          final.BandType != info.BandType ||
          (source.HasNoData && !final.HasNoData && !final.HasAlpha) ||
          !CrsMetadata.AreEquivalent(final.Wkt!, targetCrs, _projData))
         throw new InvalidDataException("Output verification failed.");
      if (File.Exists(file + ".aux.xml"))
         throw new InvalidDataException("Output requires external auxiliary metadata; standalone GeoTIFF not guaranteed.");

      token.ThrowIfCancellationRequested();
      File.Move(file, output, false);
   }

   private sealed class TemporaryDirectory : IDisposable
   {
      public string Path { get; }

      public TemporaryDirectory(string? parent = null)
      {
         Path = System.IO.Path.Combine(parent ?? System.IO.Path.GetTempPath(), "GeoAlign-" + Guid.NewGuid().ToString("N"));
         Directory.CreateDirectory(Path);
      }

      public void Dispose()
      {
         try
         {
            Directory.Delete(Path, true);
         }
         catch (IOException)
         {
         }
         catch (UnauthorizedAccessException)
         {
         }
      }
   }
}
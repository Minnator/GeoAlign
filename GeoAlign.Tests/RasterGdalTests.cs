#region

using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using GeoAlign.Core;
using NUnit.Framework;

#endregion

namespace GeoAlign.Tests;

[TestFixture]
[Category("RasterIntegration")]
[NonParallelizable]
public sealed class RasterGdalTests
{
   private RasterGeoreferencing _backend = null!;
   private string _dir = null!;

   private string _src = null!,
                  _ref = null!;

   private static string ProjData => Path.Combine(AppContext.BaseDirectory, "proj_data");

   [OneTimeSetUp]
   public async Task Setup()
   {
      _backend = new(ProjData);
      try
      {
         await _backend.CheckToolsAsync();
      }
      catch (Exception ex)
      {
         if (Environment.GetEnvironmentVariable("GEOALIGN_REQUIRE_GDAL") == "1")
            Assert.Fail("GDAL required but unavailable: " + ex.Message);
         Assert.Ignore("Optional GDAL tools unavailable. Install GDAL and set GEOALIGN_GDAL_BIN: " + ex.Message);
      }

      _dir = Path.Combine(Path.GetTempPath(), "GeoAlign raster test " + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(_dir);
      _src = Path.Combine(_dir, "historical scan.tif");
      _ref = Path.Combine(_dir, "reference map.tif");
      var ppm = Path.Combine(_dir, "source.ppm");
      var pgm = Path.Combine(_dir, "reference.pgm");
      WritePortableImage(ppm, 64, 48, 3);
      WritePortableImage(pgm, 160, 160, 1);
      await Translate("-q", "-of", "GTiff", "-a_nodata", "255", ppm, _src);
      await Translate("-q", "-of", "GTiff", "-a_srs", "EPSG:32632", "-a_ullr", "500000", "5500000", "500160", "5499840", pgm, _ref);
   }

   [OneTimeTearDown]
   public void Cleanup()
   {
      if (_dir is not null && Directory.Exists(_dir))
         Directory.Delete(_dir, true);
   }

   private static void WritePortableImage(string path, int w, int h, int bands)
   {
      using var s = File.Create(path);
      s.Write(Encoding.ASCII.GetBytes($"P{(bands == 3 ? 6 : 5)}\n{w} {h}\n255\n"));
      for (var y = 0; y < h; y++)
         for (var x = 0; x < w; x++)
            for (var b = 0; b < bands; b++)
               s.WriteByte((byte)((x * 3 + y * 5 + b * 40) % 250));
   }

   private static async Task Translate(params string[] args)
   {
      var start = RasterGeoreferencing.CreateStartInfo("gdal_translate", args, Environment.GetEnvironmentVariable("GEOALIGN_GDAL_BIN"));
      using var p = Process.Start(start)!;
      p.StandardInput.Close();
      var output = p.StandardOutput.ReadToEndAsync();
      var errors = p.StandardError.ReadToEndAsync();
      using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
      try
      {
         await p.WaitForExitAsync(timeout.Token);
      }
      catch
      {
         if (!p.HasExited)
            p.Kill(true);
         throw;
      }

      await output;
      Assert.That(p.ExitCode, Is.EqualTo(0), await errors);
   }

   private static RasterControlPoint[] ControlPoints(RasterModel model) => new Point2D[]
                                                                           {
                                                                              new(5, 5), new(58, 5), new(5, 42), new(58, 42), new(30, 25), new(19, 15),
                                                                              new(44, 23), new(24, 38),
                                                                           }
                                                                          .Select(p => new RasterControlPoint(p,
                                                                                     new(10 +
                                                                                         2 * p.X +
                                                                                         .1 * p.Y +
                                                                                         (model == RasterModel.Polynomial2 ? .002 * p.X * p.X : 0),
                                                                                         15 +
                                                                                         .2 * p.X +
                                                                                         2 * p.Y +
                                                                                         (model == RasterModel.Polynomial2 ? .003 * p.Y * p.Y : 0))))
                                                                          .ToArray();

   [Test]
   public async Task MetadataAndPreviewIncludingExternalPalette()
   {
      var s = await _backend.ReadAsync(_src);
      var r = await _backend.ReadAsync(_ref);
      Assert.That(s.IsGeoreferenced, Is.False);
      Assert.That(s.Width, Is.EqualTo(64));
      Assert.That(r.IsGeoreferenced, Is.True);
      Assert.That(r.Epsg, Is.EqualTo("EPSG:32632"));
      Assert.That(r.ToMap(new(10, 20)), Is.EqualTo(new Point2D(500010, 5499980)));
      var colorFile = _ref + ".clr";
      File.WriteAllText(colorFile, "0 255 255 255\n1 255 0 0\n2 0 255 0\n");
      try
      {
         var preview = await _backend.PreviewAsync(r, new(10, 10, 120, 100), 64);
         AssertPng(preview, 64, 53);
         var crop = await _backend.PreviewAsync(s, new(3, 4, 20, 20), 64);
         AssertPng(crop, 20, 20);
      }
      finally
      {
         File.Delete(colorFile);
      }
   }

   private static void AssertPng(byte[] bytes, int width, int height)
   {
      Assert.That(bytes.Take(8).ToArray(), Is.EqualTo(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
      Assert.That(BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)), Is.EqualTo(width));
      Assert.That(BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)), Is.EqualTo(height));
   }

   [TestCase(RasterModel.Affine)]
   [TestCase(RasterModel.Polynomial2)]
   public async Task FitsAndExportsStandaloneGeoTiff(RasterModel model)
   {
      var s = await _backend.ReadAsync(_src);
      var r = await _backend.ReadAsync(_ref);
      var original = SHA256.HashData(File.ReadAllBytes(_src));
      var points = ControlPoints(model);
      var fit = await _backend.FitAsync(s, r, points, model);
      Assert.That(fit.Rmse, Is.LessThan(1e-5));
      Assert.That(fit.Residuals.Count, Is.EqualTo(points.Length));
      var result = Path.Combine(_dir, $"result {model}.tif");
      await _backend.ExportAsync(s, result, r.Epsg!, r, points, model);
      var resultInfo = await _backend.ReadAsync(result);
      Assert.That(resultInfo.IsGeoreferenced, Is.True);
      Assert.That(resultInfo.Epsg, Is.EqualTo("EPSG:32632"));
      Assert.That(resultInfo.BandCount, Is.EqualTo(3));
      Assert.That(resultInfo.BandType, Is.EqualTo("Byte"));
      Assert.That(resultInfo.HasNoData, Is.True);
      Assert.That(File.Exists(result + ".aux.xml"), Is.False);
      Assert.That(SHA256.HashData(File.ReadAllBytes(_src)), Is.EqualTo(original));
      Assert.ThrowsAsync<IOException>(async () => await _backend.ExportAsync(s, result, r.Epsg!, r, points, model));
      var reprojected = Path.Combine(_dir, $"reproject {model}.tif");
      await _backend.ExportAsync(resultInfo, reprojected, "EPSG:25832");
      Assert.That((await _backend.ReadAsync(reprojected)).Epsg, Is.EqualTo("EPSG:25832"));
   }

   [Test]
   public async Task InvalidAndCancelledJobsDoNotPublish()
   {
      var s = await _backend.ReadAsync(_src);
      var r = await _backend.ReadAsync(_ref);
      var output = Path.Combine(_dir, "invalid.tif");
      Assert.ThrowsAsync<InvalidDataException>(async () => await _backend.ExportAsync(s, output, "EPSG:32632"));
      Assert.ThrowsAsync<InvalidDataException>(async () => await _backend.ExportAsync(s,
                                                                                      output,
                                                                                      "EPSG:32632",
                                                                                      r,
                                                                                      ControlPoints(RasterModel.Affine).Take(4).ToArray()));
      using var cts = new CancellationTokenSource();
      cts.Cancel();
      Assert.CatchAsync<OperationCanceledException>(async () => await _backend.ReadAsync(_src, cts.Token));
      Assert.That(File.Exists(output), Is.False);
   }

   [Test]
   public async Task OptionalUniversityRasterFixture()
   {
      var dir = Environment.GetEnvironmentVariable("GEOALIGN_RASTER_FIXTURE_DIR");
      if (string.IsNullOrWhiteSpace(dir))
         Assert.Ignore("Optional local university data not supplied; synthetic integration tests still run.");
      var s = await _backend.ReadAsync(Path.Combine(dir!, "TK_HISTORISCH", "Histo_TK.tif"));
      var r = await _backend.ReadAsync(Path.Combine(dir!, "DTK_AKTUELL", "DTK_aktuell.tif"));
      Assert.That((s.Width, s.Height), Is.EqualTo((1376, 790)));
      Assert.That(s.IsGeoreferenced, Is.False);
      Assert.That((r.Width, r.Height), Is.EqualTo((10130, 9522)));
      Assert.That(r.Epsg, Is.EqualTo("EPSG:32632"));
      AssertPng(await _backend.PreviewAsync(r, new(3000, 3000, 600, 600), 600), 600, 600);
      // Artificial correspondences: verify the GDAL pipeline on real files, not a historically correct placement.
      var p = new Point2D[] { new(100, 100), new(1200, 100), new(100, 650), new(1200, 650), new(650, 380), new(350, 450), new(900, 220), new(800, 570) };
      foreach (var model in new[] { RasterModel.Affine, RasterModel.Polynomial2 })
      {
         var pairs = p.Select(v => new RasterControlPoint(v,
                                                          new(1800 +
                                                              4 * v.X +
                                                              .1 * v.Y +
                                                              (model == RasterModel.Polynomial2 ? .0004 * Math.Pow(v.X - 600, 2) : 0),
                                                              2200 +
                                                              .2 * v.X +
                                                              5 * v.Y +
                                                              (model == RasterModel.Polynomial2 ? .0003 * Math.Pow(v.Y - 400, 2) : 0))))
                      .ToArray();
         Assert.That((await _backend.FitAsync(s, r, pairs, model)).Rmse, Is.LessThan(1e-5));
         var path = Path.Combine(_dir, $"university-{model}.tif");
         await _backend.ExportAsync(s, path, "EPSG:32632", r, pairs, model);
         var result = await _backend.ReadAsync(path);
         Assert.That(result.Epsg, Is.EqualTo("EPSG:32632"));
         Assert.That(result.BandCount, Is.EqualTo(3));
         Assert.That(result.BandType, Is.EqualTo("UInt16"));
      }
   }
}
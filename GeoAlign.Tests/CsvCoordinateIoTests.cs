using System.Runtime.InteropServices;
using NUnit.Framework;

namespace GeoAlign.Tests;

[TestFixture]
public sealed class CsvCoordinateIoTests
{
   [Test]
   public void WriteAndReadCsv_RoundTripsCoordinates()
   {
      var tempFile = Path.GetTempFileName();
      try
      {
         List<NamedPoint> input =
         [
            new("GCP_01", new(720000.123456, 6175000.654321)),
            new("PT_101", new(720087.036000, 6175050.250000))
         ];

         CsvCoordinateIo.WriteCsv(tempFile, CollectionsMarshal.AsSpan(input));
         var output = CsvCoordinateIo.ReadCsv(tempFile);

         Assert.That(output, Has.Count.EqualTo(2));
         Assert.That(output[0].Id, Is.EqualTo("GCP_01"));
         Assert.That(output[0].Coordinates.X, Is.EqualTo(720000.123456).Within(1e-6));
         Assert.That(output[0].Coordinates.Y, Is.EqualTo(6175000.654321).Within(1e-6));
      }
      finally
      {
         File.Delete(tempFile);
      }
   }
}
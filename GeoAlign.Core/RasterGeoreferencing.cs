using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace GeoAlign.Core;

public sealed record RasterInfo(string Path, int Width, int Height, string? Wkt,
    string? Epsg, double[]? GeoTransform, int BandCount, bool HasColorTable,
    string? BandType, bool HasNoData, bool HasAlpha, bool IsRgbCandidate)
{
    public bool IsGeoreferenced => !string.IsNullOrWhiteSpace(Wkt) && GeoTransform is { Length: 6 } g &&
        g.All(double.IsFinite) && double.IsFinite(g[1]*g[5]-g[2]*g[4]) && g[1]*g[5]-g[2]*g[4] != 0;

    // GDAL pixel/line convention: (0,0) is the upper left pixel CORNER.
    public Point2D ToMap(Point2D pixel)
    {
        if (!IsGeoreferenced) throw new InvalidOperationException("Reference needs a CRS and geotransform.");
        var g = GeoTransform!;
        return new(g[0]+pixel.X*g[1]+pixel.Y*g[2], g[3]+pixel.X*g[4]+pixel.Y*g[5]);
    }

    public bool Contains(Point2D pixel) => double.IsFinite(pixel.X) && double.IsFinite(pixel.Y) &&
        pixel.X >= 0 && pixel.Y >= 0 && pixel.X < Width && pixel.Y < Height;
}

public readonly record struct RasterWindow(int X, int Y, int Width, int Height);
public readonly record struct RasterControlPoint(Point2D SourcePixel, Point2D ReferencePixel);
public enum RasterModel { Affine = 1, Polynomial2 = 2 }
public sealed record RasterFit(RasterModel Model, double Rmse, IReadOnlyList<double> Residuals);

/// <summary>Isolated GDAL command-line backend. No GDAL assemblies or native imports in the .NET process.</summary>
public sealed class RasterGeoreferencing
{
    private readonly string? _bin;
    private readonly string? _projData;
    public RasterGeoreferencing(string? projData = null, string? binDirectory = null)
    {
        _projData = projData;
        _bin = binDirectory ?? Environment.GetEnvironmentVariable("GEOALIGN_GDAL_BIN");
    }

    private static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    // This is also used by integration tests to prepare small GDAL fixtures.
    internal static ProcessStartInfo CreateStartInfo(string command, IEnumerable<string> args, string? binDirectory)
    {
        var executable = command + (OperatingSystem.IsWindows() ? ".exe" : "");
        var start = new ProcessStartInfo
        {
            FileName = string.IsNullOrWhiteSpace(binDirectory) ? executable : Path.Combine(binDirectory, executable),
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // Do not leak GeoAlign's bundled PROJ database into a different GDAL installation.
        // Keep the user's GDAL/PROJ installation environment intact.
        start.Environment["LC_ALL"] = "C";
        start.Environment["PROJ_NETWORK"] = "OFF";
        if (!string.IsNullOrWhiteSpace(binDirectory))
        {
            var bin = Path.GetFullPath(binDirectory);
            start.FileName = Path.Combine(bin, executable);
            start.Environment.TryGetValue("PATH", out var existingPath);
            start.Environment["PATH"] = bin + Path.PathSeparator + existingPath;
            var share = Path.GetFullPath(Path.Combine(bin,"..","share"));
            var gdalData = Path.Combine(share,"gdal");
            var projData = Path.Combine(share,"proj");
            if (Directory.Exists(gdalData)) start.Environment["GDAL_DATA"] = gdalData;
            if (File.Exists(Path.Combine(projData,"proj.db")))
            {
                start.Environment["PROJ_DATA"] = projData;
                start.Environment["PROJ_LIB"] = projData;
            }
        }
        return start;
    }

    public async Task CheckToolsAsync(CancellationToken token = default)
    {
        foreach (var command in new[] { "gdalinfo", "gdal_translate", "gdaltransform", "gdalwarp" })
            await RunAsync(command,["--version"],token);
    }

    private async Task<string> RunAsync(string command, IEnumerable<string> args, CancellationToken token,
        string? input = null)
    {
        token.ThrowIfCancellationRequested();
        var start = CreateStartInfo(command,args,_bin);
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"GDAL tool '{command}' not found or cannot start. Install GDAL and set PATH (or GEOALIGN_GDAL_BIN).", ex);
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), limit.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(limit.Token);
            var output = await stdout;
            var errors = await stderr;
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{command}: {errors.Trim()}");
            return output;
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            await process.WaitForExitAsync(CancellationToken.None);
            if (!token.IsCancellationRequested) throw new TimeoutException($"{command} exceeded 5 minutes.");
            throw;
        }
        finally
        {
            // A broken stdin pipe or other I/O exception must not orphan a GDAL process.
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    public async Task<RasterInfo> ReadAsync(string path, CancellationToken token = default)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path) || Path.GetExtension(path).ToLowerInvariant() is not (".tif" or ".tiff" or ".vrt"))
            throw new InvalidDataException("Select a local TIFF/GeoTIFF file.");
        var json = await RunAsync("gdalinfo", ["-json", path], token);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var size = root.GetProperty("size");
        var width = size[0].GetInt32(); var height = size[1].GetInt32();
        if (width <= 0 || height <= 0) throw new InvalidDataException("Invalid raster dimensions.");
        string? wkt = root.TryGetProperty("coordinateSystem", out var cs) && cs.TryGetProperty("wkt", out var wk) ? wk.GetString() : null;
        double[]? gt = root.TryGetProperty("geoTransform", out var geo) ? geo.EnumerateArray().Select(e => e.GetDouble()).ToArray() : null;
        var bands = root.GetProperty("bands").EnumerateArray().ToArray();
        if (bands.Length == 0) throw new InvalidDataException("Raster has no bands.");
        string? type = bands[0].GetProperty("type").GetString();
        string? Color(JsonElement b) => b.TryGetProperty("colorInterpretation", out var c) ? c.GetString() : null;
        // CRS authority detection is advisory. Retain the original WKT for GDAL.
        string? epsg = wkt is null ? null : CrsMetadata.IdentifyEpsg(wkt, _projData);
        return new(path, width, height, wkt, epsg, gt, bands.Length,
            bands[0].TryGetProperty("colorTable", out _), type,
            bands.All(b => b.TryGetProperty("noDataValue", out _)), bands.Any(b => Color(b) == "Alpha"),
            bands.Length == 3 && (Color(bands[0]) == "Red" ||
            (Color(bands[0]) == "Gray" && Color(bands[1]) == "Undefined" && Color(bands[2]) == "Undefined")));
    }

    // ArcGIS .clr sidecar maps integer class values to RGB; don't stretch these categories.
    public static (byte R, byte G, byte B)[]? ReadExternalPalette(string rasterPath)
    {
        var path = File.Exists(rasterPath + ".clr") ? rasterPath + ".clr" : Path.ChangeExtension(rasterPath, ".clr");
        if (!File.Exists(path)) return null;
        var palette = Enumerable.Range(0, 256).Select(i => ((byte)i,(byte)i,(byte)i)).ToArray();
        var count = 0;
        foreach (var line in File.ReadLines(path))
        {
            var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 0 || p[0].StartsWith('#')) continue;
            if (p.Length != 4 || !byte.TryParse(p[0], out var i) || !byte.TryParse(p[1], out var r) ||
                !byte.TryParse(p[2], out var g) || !byte.TryParse(p[3], out var b))
                throw new InvalidDataException("Unsupported .clr palette (expected 8-bit class and RGB values).");
            palette[i] = (r,g,b); count++;
        }
        return count == 0 ? null : palette;
    }

    public async Task<byte[]> PreviewAsync(RasterInfo raster, RasterWindow region, int maxSize = 1600,
        CancellationToken token = default)
    {
        if (maxSize is < 64 or > 4096 || region.Width <= 0 || region.Height <= 0 || region.X < 0 || region.Y < 0 ||
            (long)region.X+region.Width > raster.Width || (long)region.Y+region.Height > raster.Height)
            throw new ArgumentOutOfRangeException(nameof(region));
        using var temp = new TemporaryDirectory();
        var png = Path.Combine(temp.Path, "preview.png");
        var scale = Math.Min(1.0, maxSize / (double)Math.Max(region.Width, region.Height));
        var sizeX = Math.Max(1, (int)Math.Round(region.Width*scale));
        var sizeY = Math.Max(1, (int)Math.Round(region.Height*scale));
        var args = new List<string> { "-q", "-srcwin", N(region.X), N(region.Y), N(region.Width), N(region.Height),
            "-outsize", N(sizeX), N(sizeY), "-r", "nearest", "-ot", "Byte", "-a_nodata", "none", "-mask", "none" };
        var palette = raster.BandCount == 1 && !raster.HasColorTable ? ReadExternalPalette(raster.Path) : null;
        if (palette is not null)
        {
            var vrt = Path.Combine(temp.Path,"palette.vrt");
            args.AddRange(["-of","VRT","-b","1",raster.Path,vrt]);
            await RunAsync("gdal_translate",args,token);
            var xml = XDocument.Load(vrt);
            var band = xml.Root!.Element("VRTRasterBand")!;
            band.Element("ColorInterp")?.Remove();
            band.Element("ColorTable")?.Remove();
            band.AddFirst(new XElement("ColorInterp","Palette"), new XElement("ColorTable",palette.Select(c =>
                new XElement("Entry",new XAttribute("c1",c.R),new XAttribute("c2",c.G),new XAttribute("c3",c.B),new XAttribute("c4",255)))));
            xml.Save(vrt);
            await RunAsync("gdal_translate",["-q","-of","PNG","-expand","rgb",vrt,png],token);
        }
        else
        {
            if (raster.HasColorTable) args.AddRange(["-b","1","-expand","rgb"]);
            else if (raster.BandCount >= 3) args.AddRange(["-b","1","-b","2","-b","3","-colorinterp","red,green,blue"]);
            else args.AddRange(["-b","1"]);
            // The exercise's UInt16 RGB values are already in 0..255. Generic high-dynamic-range
            // TIFFs may need contrast adjustment in an external viewer; this is only a click preview.
            args.AddRange(["-of","PNG",raster.Path,png]);
            await RunAsync("gdal_translate",args,token);
        }
        return await File.ReadAllBytesAsync(png,token);
    }

    public static void ValidateControlPoints(RasterInfo source, RasterInfo reference, IReadOnlyList<RasterControlPoint> points, RasterModel model)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        if (!reference.IsGeoreferenced) throw new InvalidDataException("Reference needs a valid CRS and geotransform.");
        var minimum = model == RasterModel.Affine ? 5 : 7; // Exercise requirements, with redundancy.
        if (points.Count < minimum || points.Count > 128) throw new InvalidDataException($"Use {minimum} to 128 control points.");
        var src = new HashSet<Point2D>(); var dst = new HashSet<Point2D>();
        foreach (var p in points)
        {
            if (!source.Contains(p.SourcePixel) || !reference.Contains(p.ReferencePixel))
                throw new InvalidDataException("Control point is outside its raster.");
            if (!src.Add(p.SourcePixel) || !dst.Add(p.ReferencePixel))
                throw new InvalidDataException("Duplicate control point positions.");
        }
        // Reject rank-deficient source and destination configurations before asking GDAL
        // to fit forward and inverse polynomials. Normalized modified Gram-Schmidt.
        CheckRank(points.Select(p => p.SourcePixel).ToArray(),model);
        CheckRank(points.Select(p => p.ReferencePixel).ToArray(),model);
    }

    private static void CheckRank(Point2D[] p, RasterModel model)
    {
        var cx = p.Average(v=>v.X); var cy = p.Average(v=>v.Y);
        var s = p.Max(v=>Math.Max(Math.Abs(v.X-cx),Math.Abs(v.Y-cy)));
        if (!(s>0)) throw new InvalidDataException("Degenerate control point positions.");
        var k = model == RasterModel.Affine ? 3 : 6;
        var columns = Enumerable.Range(0,k).Select(_=>new double[p.Length]).ToArray();
        for (int i=0;i<p.Length;i++)
        {
            var x=(p[i].X-cx)/s; var y=(p[i].Y-cy)/s;
            columns[0][i]=1; columns[1][i]=x; columns[2][i]=y;
            if(k==6) { columns[3][i]=x*x; columns[4][i]=x*y; columns[5][i]=y*y; }
        }
        for(int j=0;j<k;j++)
        {
            var a=columns[j];
            for(int pass=0;pass<2;pass++) for(int l=0;l<j;l++)
            {
                var b=columns[l]; double dot=0;
                for(int i=0;i<a.Length;i++) dot+=a[i]*b[i];
                for(int i=0;i<a.Length;i++) a[i]-=dot*b[i];
            }
            var norm=Math.Sqrt(a.Sum(v=>v*v));
            if(norm<1e-8*Math.Sqrt(p.Length)) throw new InvalidDataException("Control points are poorly distributed; use points across the entire map.");
            for(int i=0;i<a.Length;i++) a[i]/=norm;
        }
    }

    private async Task<string> CreateGcpVrtAsync(RasterInfo source,RasterInfo reference,IReadOnlyList<RasterControlPoint> points,
        RasterModel model,string directory,CancellationToken token)
    {
        ValidateControlPoints(source,reference,points,model);
        var unit=CrsMetadata.GetCoordinateUnit(reference.Wkt,_projData) ?? throw new InvalidDataException("Reference CRS unit unknown.");
        var srs=Path.Combine(directory,"reference.prj");
        await File.WriteAllTextAsync(srs,reference.Wkt!,token);
        var vrt=Path.Combine(directory,"gcps.vrt");
        var args=new List<string>{"-q","-of","VRT","-a_srs",srs};
        if(source.IsRgbCandidate) args.AddRange(["-colorinterp","red,green,blue"]);
        foreach(var p in points)
        {
            var map=reference.ToMap(p.ReferencePixel);
            CoordinateUnit.Validate(map,unit,"Reference");
            args.AddRange(["-gcp",N(p.SourcePixel.X),N(p.SourcePixel.Y),N(map.X),N(map.Y)]);
        }
        args.AddRange([source.Path,vrt]);
        await RunAsync("gdal_translate",args,token);
        return vrt;
    }

    public async Task<RasterFit> FitAsync(RasterInfo source,RasterInfo reference,IReadOnlyList<RasterControlPoint> points,
        RasterModel model,CancellationToken token=default)
    {
        using var temp=new TemporaryDirectory();
        var vrt=await CreateGcpVrtAsync(source,reference,points,model,temp.Path,token);
        var input=string.Join("\n",points.Select(p=>$"{N(p.SourcePixel.X)} {N(p.SourcePixel.Y)}"))+"\n";
        var result=await RunAsync("gdaltransform",["-order",N((int)model),"-to","SRC_METHOD=GCP_POLYNOMIAL",vrt],token,input);
        var rows=result.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(rows.Length!=points.Count) throw new InvalidOperationException("GDAL returned incomplete control point results.");
        var residuals=new double[points.Count];
        for(int i=0;i<rows.Length;i++)
        {
            var fields=rows[i].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length<2 || !double.TryParse(fields[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var x) ||
                !double.TryParse(fields[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var y))
                throw new InvalidOperationException("GDAL could not transform a control point.");
            var map=reference.ToMap(points[i].ReferencePixel);
            residuals[i]=double.Hypot(x-map.X,y-map.Y);
            if(!double.IsFinite(residuals[i])) throw new InvalidOperationException("Non-finite control point residual.");
        }
        var max=residuals.Max();
        var rmse=max==0?0:max*Math.Sqrt(residuals.Average(v=>(v/max)*(v/max)));
        if(!double.IsFinite(rmse)) throw new InvalidOperationException("Invalid RMSE.");
        return new(model,rmse,Array.AsReadOnly(residuals));
    }

    public async Task ExportAsync(RasterInfo source,string output,string targetCrs,RasterInfo? reference=null,
        IReadOnlyList<RasterControlPoint>? points=null,RasterModel model=RasterModel.Affine,CancellationToken token=default)
    {
        output=Path.GetFullPath(output);
        if(Path.GetExtension(output).ToLowerInvariant() is not (".tif" or ".tiff")) throw new InvalidDataException("Output must be TIFF.");
        if(File.Exists(output) || File.Exists(output+".aux.xml") || File.Exists(output+".ovr") || File.Exists(output+".clr") || File.Exists(Path.ChangeExtension(output,".tfw")))
            throw new IOException("Output or its sidecar already exists. Choose a new name.");
        if(string.IsNullOrWhiteSpace(targetCrs)) throw new InvalidDataException("Target CRS is required.");
        if(CrsMetadata.GetCoordinateUnit(targetCrs,_projData) is null) throw new InvalidDataException("Unsupported target CRS.");
        if(reference is null && !source.IsGeoreferenced) throw new InvalidDataException("Reprojection needs a georeferenced source raster.");
        if(reference is null) _=CrsMetadata.GetCoordinateUnit(source.Wkt,_projData);
        if(source.BandCount == 1 && !source.HasColorTable && ReadExternalPalette(source.Path) is not null)
            throw new NotSupportedException("Exporting a raster with an external .clr palette is not supported; convert its palette to an embedded color table first. It can still be used as reference.");
        // Temporary directory beside the final file: publish by same-filesystem move only on success.
        using var temp=new TemporaryDirectory(Path.GetDirectoryName(output));
        var input=source.Path;
        var args=new List<string>{"-q","-of","VRT","-r","near","-et","0","-t_srs",targetCrs,"-ovr","NONE"};
        if(reference is not null)
        {
            input=await CreateGcpVrtAsync(source,reference,points??throw new ArgumentNullException(nameof(points)),model,temp.Path,token);
            args.AddRange(["-order",N((int)model),"-to","SRC_METHOD=GCP_POLYNOMIAL"]);
        }
        if(!source.HasNoData && !source.HasAlpha) args.Add("-dstalpha");
        var warped=Path.Combine(temp.Path,"warped.vrt");
        args.AddRange([input,warped]);
        await RunAsync("gdalwarp",args,token);
        var info=await ReadAsync(warped,token);
        if(!info.IsGeoreferenced || (long)info.Width*info.Height>200_000_000L || (long)info.Width*info.Height*info.BandCount>400_000_000L)
            throw new InvalidDataException("Invalid or oversized output grid; check control points and CRS.");
        var file=Path.Combine(temp.Path,"result.tif");
        await RunAsync("gdal_translate",["-q","-of","GTiff","-co","TILED=YES","-co","COMPRESS=DEFLATE","-co","BIGTIFF=IF_SAFER",warped,file],token);
        var final=await ReadAsync(file,token);
        if(!final.IsGeoreferenced || final.Width!=info.Width || final.Height!=info.Height ||
            final.BandCount!=info.BandCount || final.BandType!=info.BandType ||
            (source.HasNoData && !final.HasNoData && !final.HasAlpha) ||
            !CrsMetadata.AreEquivalent(final.Wkt!,targetCrs,_projData))
            throw new InvalidDataException("Output verification failed.");
        if(File.Exists(file+".aux.xml")) throw new InvalidDataException("Output requires external auxiliary metadata; standalone GeoTIFF not guaranteed.");
        token.ThrowIfCancellationRequested();
        File.Move(file,output,overwrite:false);
    }

    private sealed class TemporaryDirectory:IDisposable
    {
        public string Path {get;}
        public TemporaryDirectory(string? parent=null)
        { Path=System.IO.Path.Combine(parent??System.IO.Path.GetTempPath(),"GeoAlign-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path); }
        public void Dispose(){try{Directory.Delete(Path,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}

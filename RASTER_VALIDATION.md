# Raster validation — GeoAlign

Base commit: 6efa402e2315c4c9543dd73ccfd2df05f9afda9f (feature/geoalign-improvements).
The baseline push workflow 47020063702 was confirmed successful before this update.
No repository changes were made remotely. Copy the full replacement files only onto
this commit (or reconcile newer changes manually). No course data belongs in Git.

## Setup

Install GDAL 3.8+ separately. On Windows OSGeo4W can be used from its shell, or use
Conda from an existing Conda installation:

```powershell
conda create -n geoalign-gdal --override-channels -c conda-forge "gdal>=3.8,<4"
conda env list
# Replace this with the actual directory listed by conda env list:
$env:GEOALIGN_GDAL_BIN = 'C:\Users\YOUR_USER\miniconda3\envs\geoalign-gdal\Library\bin'
& "$env:GEOALIGN_GDAL_BIN\gdalinfo.exe" --version
```

On Linux `sudo apt install gdal-bin`; on macOS `brew install gdal`.
Without GDAL, the existing vector workflow and geometry-only tests still run. The
raster integration suite is skipped locally unless GDAL is installed. CI sets
`GEOALIGN_REQUIRE_GDAL=1`, so missing GDAL is a test failure on all four runners.
The university fixture test is independently skipped when its data path is absent.

## Local automated tests (PowerShell)

```powershell
git status --short
git rev-parse --short HEAD
dotnet build -c Release -p:PublishAot=false
$env:GEOALIGN_REQUIRE_GDAL = '1'
# Extract Georeferenzierung.zip; set the actual root containing both directories:
$env:GEOALIGN_RASTER_FIXTURE_DIR = 'C:\Data\Georeferenzierung'
dotnet test GeoAlign.Tests -c Release --no-build --no-restore
```

The raster geometry tests check coordinate conversion (including rotation), bounds,
minimum points, duplicates, rank deficiency, missing georeferencing, and .clr parsing.
RasterIntegration tests create synthetic TIFFs and check metadata, cropped previews,
affine/polynomial fits, residuals, exports, reprojection, preservation of original
files, overwrite rejection, cancellation and no output on invalid input. The opt-in
university fixture exercises both models on the supplied original TIFFs using
artificial control point correspondences (not geographic feature matches).

## Actual supplied data inspected

| File | Dimensions | Metadata |
|---|---|---|
| TK_HISTORISCH/Histo_TK.tif | 1376 × 790 | no CRS; 3 UInt16 bands, NoData 256 |
| DTK_AKTUELL/DTK_aktuell.tif | 10130 × 9522 | EPSG:32632, 1 Int16 band, NoData 128, external .clr |

Reference origin: (571136.651436327, 5550577.285279904), pixel spacing 1.25 m,
negative Y. The historic TIFF's apparent scan-density transform is not a map CRS.
Keep all reference sidecars together, especially .clr, .tfw and .aux.xml.

## Manual acceptance — examination exercise

1. `dotnet run --project GeoAlign.Desktop -c Release --no-build -p:PublishAot=false`
2. Confirm ordinary vector alignment still produces RMSE 0.6 with all five original
   Helmert controls and approximately zero with GCP_05 disabled. Check export and plot.
3. Open Raster / TIFF. Open Histo_TK.tif as source and DTK_aktuell.tif as reference.
   Expect historical CRS unknown; reference EPSG:32632; both map previews visible,
   including reference colors from .clr. Zoom in on both maps; pan; reset views.
4. Set five or more *actual matching landmarks* spread across the overlap. Possible
   search areas on the supplied maps include Euerbach, Geldersheim, Sömmersdorf,
   Egenhausen, Vasbühl, Schwebenried and Schleerieth. Choose an unchanged precise
   feature, not a town-name label or a modern road intersection that did not exist.
5. Select Affine and Calculate. Expect finite residuals and RMSE in metres; actual
   values depend on selected points. Check disabling a pair, recalculation, undo,
   minimum points and export invalidation. Try Polynomial 2 with >=7 suitable pairs.
6. Export a new TIFF to a normal folder, not a geodatabase. Verify the GeoTIFF in
   ArcGIS Pro: add both reference and output, inspect spatial reference, transparency,
   overlay, especially independent checkpoints not used for fitting. A low RMSE alone
   does not establish historical geographic accuracy. Do not submit artificial test GCPs.
7. Optional: reopen exported TIFF in Reproject raster mode and export EPSG:25832.
   Verify the new CRS and geographic alignment in ArcGIS Pro.
8. Check missing GDAL, missing reference CRS, invalid EPSG, cancellation, existing
   output path, and changing mode/model/target after calculation. No original file
   should be modified. Check DE and EN, narrow window, zoom and pan.

## Build and artifact gate

After successful local build/tests/GUI acceptance:

```powershell
git diff --check
git add GeoAlign.Core GeoAlign.Desktop GeoAlign.Tests .github/workflows/ci.yml README.md RASTER_VALIDATION.md
git diff --cached --stat
git diff --cached --check
git commit -m "feat: add optional GDAL raster georeferencing [artifacts]"
git push origin feature/geoalign-improvements
```

CI installs GDAL separately (Windows Conda prefix, Linux system package, macOS
Homebrew) and requires the integration tests. The existing publishing modes and
artifact names remain unchanged. Review all four TRX and application artifacts;
launch the packaged app on each platform with and without GDAL installed. Do not
merge master or create a release tag before acceptance.

## Checks executed during preparation (not .NET test results)

GDAL 3.10.3 system library via its C utility API, with the same argument sequences
as the C# backend: both original raster previews, 600 × 600 reference crop compared
pixel-by-pixel with .clr (360,000 RGB pixels identical), artificial affine and
second-order polynomial fits (RMSE approximately 1.01e-7 m, 8 GCPs), each exported
as GeoTIFF in EPSG:32632 and EPSG:25832. The outputs retained three UInt16 bands,
NoData 256 and embedded CRS; no external .aux.xml required. Small synthetic TIFFs
also passed both fits (RMSE zero within the output precision), standalone output
checks, and subsequent reprojection to EPSG:25832. XAML and YAML parsed successfully.
The C# compiler, NUnit runner, real Avalonia window and actual CLI executables were
not available in the preparation environment; these tests used GDAL library utility
entry points, not the C# process wrapper or GUI. Cross-platform new CI is unverified.

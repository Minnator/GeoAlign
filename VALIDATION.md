# GeoAlign – finalization acceptance checklist

This update is based on `feature/geoalign-improvements`, commit `30137864f73a3462306f604c8a3556352a4bba24`. Apply the complete replacement files on that branch only. Before applying, check for uncommitted changes or newer commits. The earlier CI run 47013857790 passed; this does not certify the new update.

## Local gate (PowerShell)

Close the running application, then run:

```powershell
git status --short
git rev-parse --short HEAD
dotnet clean -c Release
dotnet build -c Release -p:PublishAot=false
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
dotnet test GeoAlign.Tests -c Release --no-build --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
dotnet run --project GeoAlign.Desktop -c Release --no-build -p:PublishAot=false
```

All tests must pass. Test count can change with future commits. New coverage includes native CRS units, invalid angular coordinates, duplicate matches, stable fits, degeneracy, matrix decomposition, quoted CSV IDs, failed CSV exports, malformed Shapefile records and CRS mismatch, uniform multi-layer GeoPackages, mixed-SRS rejection and RTree handling.

## Manual UI and numerical acceptance

| Check | Expected outcome |
|---|---|
| `GeoAlign.Desktop/TestData/source.csv` and `reference.csv`, Alignment only, Helmert, all five GCPs | 7 source points, 5 active controls, RMSE about 0.6 unknown coordinate units; GCP_05 residual about 1.2 and warning. |
| Disable GCP_05, calculate again | RMSE displayed as 0, GCP_05 residual about 1.5, 4 active controls; details show scale about 1.005, rotation about 30 degrees. |
| Toggle a control or change mode/model/CRS | Prior result clears, export disabled; calculate restores valid result. |
| Switch language with valid result | Result remains; labels and status presentation follow selected language. |
| Open/collapse details, resize window | Matrix and parameter details are optional; table and plot remain usable. |
| Zoom, pan, reset, change residual-vector factor | Plot changes only, not point coordinates, RMSE or export. |
| `source_wgs84.csv`, Reprojection only, EPSG:4326 -> EPSG:25832 | First point at (500000, 5427455.781077), approximately; no alignment RMSE or global affine matrix. |
| `source_wgs84.csv` / `reference_utm32.csv`, Combined, matching CRS, Rigid | RMSE near zero metres; matrix applies only after reprojection. |
| Original projected reference coordinates with target EPSG:4326 | Calculation rejects implausible longitude/latitude; red error; no stale export. |
| CSV without declared CRS | No automatic CRS guess; unknown units where applicable. |
| CSV export and re-import, including quoted ID | Point count and IDs preserved, six decimal export unchanged. |
| Known CRS geographic point file / target projected CRS | Valid source CRS accepted, incompatible original-format export restricted; point CSV remains possible. |
| Shapefile original-format export | New file and sidecars, correct CRS, unchanged source. Inspect with an independent GIS viewer. |
| GeoPackage uniform multi-layer export | All feature-layer SRS IDs, blobs, extents and supported RTree indexes consistent; source unchanged. Mixed SRS must fail without leaving a partial output. |
| GeoPackage RTree export on a system without native RTree | Clear error, no new output; do not interpret this as successful indexed export. |

For the WGS84 tests, use the previously created sample files or create a CSV with `ID,X,Y` and `GCP_01,9,49`. A single point suffices for Reprojection only. Combined requires at least two non-coincident matching points.

## Push and CI artifact gate

After the build, tests and practical checks pass, review the diff and stage only the intended files. For an artifact build on the feature branch:

```powershell
git diff --check
git status --short
git add .github/workflows/ci.yml GeoAlign.Core GeoAlign.Desktop GeoAlign.Tests README.md VALIDATION.md
git diff --cached --stat
git diff --cached --check
git commit -m "feat: finalize GeoAlign diagnostics and spatial export [artifacts]"
git push origin feature/geoalign-improvements
```

Do not create a release tag. In https://github.com/Minnator/GeoAlign/actions open the workflow for the exact new commit. Require all four build/test/publish jobs to succeed. Expected application artifacts are `GeoAlign-win-x64`, `GeoAlign-linux-x64`, `GeoAlign-osx-arm64`, and `GeoAlign-osx-x64`; each has a corresponding `TestResults-*` artifact. The workflow verifies the executable, PROJ database and license files. Download and unpack each application package on its intended architecture, install required native system dependencies, launch it, perform at least one reprojection and alignment, and export a result. A successful CI publish is not a GUI runtime test. Intel macOS uses self-contained publishing, not Native AOT. Older macOS versions are outside the verified scope.

## Remaining limits / release gates

- Actual C# compilation, automated tests, Avalonia rendering and all four published applications require execution on the intended systems. This source update is not a compiled release.
- The bundled Windows SQLite binary appears to omit RTree; the new tests exercise rejection when RTree is unavailable and full rebuild where supported. Replacing the binary is a separate reviewed platform dependency task.
- GeoPackages with mixed SRS, non-standard feature triggers or unsupported extensions are rejected rather than silently modified. The RTree detection recognizes expected trigger names/schema, not a proof of every possible custom trigger implementation.
- The application does not implement full geodesic fitting or arbitrary 3D/compound CRS. Legal longitude/latitude range is a plausibility check, not CRS identification.
- Actual GUI/native-library smoke tests, review of the final diff, and approval before any PR merge remain necessary.

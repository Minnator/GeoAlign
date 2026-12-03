# GeoAlign

GeoAlign is a cross-platform desktop application for coordinate reprojection and geometric alignment of spatial datasets. It uses Avalonia UI, PROJ and SQLite.

## Features and workflow

1. Load a source dataset and, for alignment, a reference dataset. Corresponding control points are matched by case-insensitive ID; ambiguous matching IDs must be corrected.
2. Select a transformation mode, CRS and alignment model as applicable. CRS is detected from supported spatial metadata; CSV and other text files do not declare a CRS. Unknown CRS must not be guessed from numeric coordinates.
3. Calculate, review the point table and plot, and deselect questionable control points if needed. Calculate again after changing any setting or selection.
4. Review the optional transformation details and export the results. Export is disabled while the calculation is invalid or missing.

| Mode | Reprojection | Alignment | Control points required |
|---|---|---|---|
| Reprojection only | Yes | No | No |
| Alignment only | No | Yes | Yes |
| Combined | Yes | Yes | Yes |

Combined transformations apply PROJ reprojection before geometric alignment. Alignment only fits coordinates directly; it is not a substitute for CRS conversion. If both input and reference CRS are known and differ, use Combined. When only the source CRS is known, alignment assumes that CRS for the output and warns. When the source is local and the reference CRS is known, alignment can establish the output CRS.

| Model | Parameters | Minimum control points |
|---|---|---|
| Rigid | Translation, rotation | 2 distinct |
| Helmert | Translation, rotation, uniform scale | 2 distinct |
| Affine | General invertible 2D affine matrix | 3 non-collinear |

The solver centers and normalizes coordinates and rejects degenerate configurations. The fit minimizes ordinary, unweighted Euclidean control-point residuals. The RMSE is the root mean square of the residual magnitudes of active controls, in the output coordinate unit. Unknown units are not assumed to be metres. Angular residuals are in degrees, not geodesic distances. Visual warnings for large residuals are a heuristic, not a statistical outlier test. Excluded controls remain visible, and do not influence the fitted model or RMSE. Coordinate displays are rounded to at most six fractional digits; internal calculations retain double precision. CSV export uses the established fixed six-decimal format.

The optional transformation details show the affine alignment matrix, translation, rotation and scale (and shear for affine). For affine, the displayed decomposition is `L = R(theta) * [sx, shear; 0, sy]`; negative `sy` denotes a reflection. For Combined, this matrix describes only the alignment after PROJ, not the entire nonlinear coordinate transformation. Pure reprojection does not have a general affine matrix.

The point plot supports zoom, pan, reset, residual-vector exaggeration and separate coordinate frames when CRS differ or the original and output coordinates are far apart. Separate frames are independently scaled; their visual sizes are not a physical-distance comparison. Exaggeration does not affect the fit.

## Input and export

- CSV/TXT/TSV/XYZ: point IDs and X/Y coordinates. Text exports use CSV, with quoted IDs where necessary. Multiline IDs are unsupported. Invalid or unparseable text rows may be skipped on import; check the loaded count.
- GeoJSON, GPX and KML: standard WGS84 geographic coordinates. Original-format export is available only for compatible output coordinates; otherwise use point CSV. Unsupported complex or legacy geometry/CRS representations are rejected.
- Shapefile: point records are used for matching; supported spatial records can be transformed on export. CRS metadata is copied or updated and the index rebuilt. Use a new filename; accompanying files are part of the dataset.
- GeoPackage: point records are used for matching; standard supported geometry types are transformed in a database snapshot. Multiple feature layers are supported only if they share one SRS ID. Multiple-layer point IDs include the table name and row ID. CRS metadata, geometry envelopes and feature extents are updated together. Standard recognized RTree trigger sets are supported if the native SQLite build provides RTree. Other extensions/triggers, mixed SRS and unsupported geometry representations are rejected on the relevant import/export path. Use a new filename. The currently bundled Windows SQLite library may lack RTree; use an RTree-enabled compatible SQLite build or export the loaded points as CSV.

Import and alignment are point-oriented, not general GIS topology editing. CSV exports the loaded point records, not arbitrary line/polygon geometry or attributes. Z/M ordinates are preserved where the format supports them, but not transformed. Do not edit spatial input files externally between loading and exporting; reload after such changes. GeoAlign supports ordinary projected 2D CRS and degree-based geographic 2D CRS. It checks declared CRS compatibility and legal geographic bounds, but cannot prove the true CRS of a metadata-free dataset or that a coordinate is in a projection's area of use. Near-antimeridian/geodesic alignment is not supported as a specialized workflow.

## Raster georeferencing (optional GDAL tools)

The Raster / TIFF button opens a separate workspace; existing vector operations
remain unchanged. Install GDAL 3.8+ command-line tools separately (`gdalinfo`,
`gdal_translate`, `gdaltransform`, `gdalwarp`). Windows: OSGeo4W shell or a dedicated
Conda environment; Ubuntu: `sudo apt install gdal-bin`; macOS: `brew install gdal`.
See https://gdal.org/en/stable/download.html. Set `GEOALIGN_GDAL_BIN` if needed,
pointing at the GDAL executable directory (Conda on Windows: `Library/bin`). GDAL
runs in separate processes and is not included in the release packages.

1. Open a source TIFF and a georeferenced reference TIFF. Its CRS is detected.
2. Select corresponding features by clicking left then right; scroll to zoom and
   drag to pan. Detailed crops are loaded asynchronously.
3. Choose affine (at least five active pairs) or polynomial order 2 (at least seven).
   Calculate; inspect RMSE and residuals in reference CRS units. Disable or delete
   pairs and recalculate as needed.
4. Export to a new standalone GeoTIFF. The target CRS defaults to the reference;
   an alternate EPSG code can reproject during export. For existing georeferenced
   rasters, choose Reproject raster instead. Pixel resampling uses nearest neighbour.
5. Check positional accuracy by overlaying the output and reference in a GIS.

Scope: ordinary 2D TIFF/GeoTIFF raster files. The ArcGIS external `.clr` palette
is supported for reference previews; export of an external-palette source is
rejected rather than silently dropping the palette. GCP sessions and direct manual
entry of target map coordinates without a reference raster are not yet supported.
There is no internal result-map overlay; use GIS for visual acceptance. See
[RASTER_VALIDATION.md](RASTER_VALIDATION.md) for all limitations and verification.

## Target platforms

| Operating system | Architecture | Runtime identifier | Publishing |
|---|---|---|---|
| Windows | x64 | win-x64 | Native AOT |
| Linux | x64 | linux-x64 | Native AOT |
| macOS | Apple Silicon | osx-arm64 | Native AOT |
| macOS | Intel | osx-x64 | Self-contained |

Older OS versions are not explicitly supported. The CI reference systems are listed in `.github/workflows/ci.yml`. Packages do not need a separate .NET runtime, but native system dependencies may be necessary. Extract the archive before launching; keep the accompanying libraries and `proj_data` directory alongside the executable.

### Windows

Launch `GeoAlign.Desktop.exe`. The Microsoft Visual C++ Redistributable may be required.

### Linux

Ubuntu 24.04 is the CI reference environment. Install matching native dependencies, for example:

```bash
sudo apt update
sudo apt install libproj25 proj-data libsqlite3-0
./GeoAlign.Desktop
```

### macOS

Install PROJ and its native dependencies using Homebrew, choose the correct architecture package and launch:

```bash
brew install proj
./GeoAlign.Desktop
```

The packaged PROJ library may require the corresponding Homebrew dependency versions. The PROJ library and `proj.db` must be compatible; do not replace one independently without checking compatibility.

## Development and verification

Requirements: .NET 11 SDK, Git and platform-native dependencies. See `.github/workflows/ci.yml` for runner-specific preparation.

```bash
git clone https://github.com/Minnator/GeoAlign.git
cd GeoAlign
dotnet build -c Release -p:PublishAot=false
dotnet test GeoAlign.Tests -c Release --no-build --no-restore
dotnet run --project GeoAlign.Desktop -p:PublishAot=false
```

Native AOT additionally requires platform-specific compilers and linkers. See [VALIDATION.md](VALIDATION.md) for a manual acceptance and packaging checklist.

## Continuous integration

GitHub Actions builds and tests all four target architectures. Application packages and TRX test-result artifacts are generated on `workflow_dispatch`, on version tags, or when the head commit of a branch push contains `[artifacts]` (and includes a workflow-triggering change). Only pushed tags starting with `v` create a GitHub Release. A normal test push with `[artifacts]` does not publish a release or merge anything.

## License

See `LICENSE` and `THIRD-PARTY-NOTICES.txt` for licensing information.


# GeoAlign

GeoAlign is a cross-platform desktop application for coordinate
reprojection and geometric alignment of spatial datasets.

## Features

- Coordinate reference system transformations using PROJ
- Rigid, Helmert and affine transformations
- Control point matching
- Residual and RMSE calculation
- Import and export of spatial datasets
- Cross-platform desktop interface using Avalonia UI

## Transformation Modes

| Mode | Reprojection | Alignment | Control Points Required |
|---|---|---|---|
| Reprojection only | Yes | No | No |
| Alignment only | No | Yes | Yes |
| Combined | Yes | Yes | Yes |

Combined transformations apply CRS reprojection before
geometric alignment.

Changing transformation settings or control point selection
invalidates previously calculated results.

RMSE and residuals are available for alignment modes.

For certain CRS changes, export is currently restricted to CSV
to avoid inconsistent spatial reference metadata.

## Target Platforms

| Operating System | Architecture | Runtime Identifier |
|---|---|---|
| Windows | x64 | win-x64 |
| Linux | x64 | linux-x64 |
| macOS | Apple Silicon | osx-arm64 |
| macOS | Intel | osx-x64 |

Older operating system versions are not explicitly supported.
Platform compatibility is continuously checked through GitHub Actions.

## Installation

Download the appropriate package from GitHub Releases or
the artifacts of a successful GitHub Actions workflow.

Extract the archive before launching the application.
Keep the native libraries and the proj_data directory alongside
the executable.

All published packages are self-contained and do not require
a separate .NET installation.

Windows, Linux and macOS ARM64 use Native AOT.
macOS Intel uses regular self-contained publishing.

### Windows

Launch GeoAlign.Desktop.exe.

The Microsoft Visual C++ Redistributable may be required.

### Linux

Ubuntu 24.04 is the current CI reference environment.

Install the required native dependencies:

```bash
sudo apt update
sudo apt install libproj25 proj-data libsqlite3-0
```

Launch the application:

```bash
./GeoAlign.Desktop
```

### macOS

Install PROJ and its native dependencies using Homebrew:

```bash
brew install proj
```

Launch the application:

```bash
./GeoAlign.Desktop
```

Select the correct architecture for your Mac.

The packaged PROJ library may require the corresponding
Homebrew dependency versions.

## Development

Requirements:

- .NET 11 SDK
- Platform-specific native dependencies
- Git

Clone the repository:

```bash
git clone https://github.com/Minnator/GeoAlign.git
cd GeoAlign
```

Prepare the native dependencies for your platform.
See .github/workflows/ci.yml for the corresponding setup steps.

Build the solution:

```bash
dotnet build -p:PublishAot=false
```

Run the automated tests:

```bash
dotnet test GeoAlign.Tests
```

Start the desktop application:

```bash
dotnet run --project GeoAlign.Desktop -p:PublishAot=false
```

Native AOT publishing additionally requires platform-specific
native compiler and linker tools.

## Native Dependencies

GeoAlign uses PROJ for coordinate transformations and SQLite
for GeoPackage access.

The PROJ library and proj.db must be compatible.
Do not replace either component independently without checking
compatibility.

On Linux and macOS, additional system libraries may be required.

## Continuous Integration

GitHub Actions automatically builds and tests GeoAlign on
all four target architectures.

Release artifacts are generated on version tags and
manually triggered workflow runs.
Version tags starting with v trigger the release workflow.

## License

See LICENSE and THIRD-PARTY-NOTICES.txt for licensing information.

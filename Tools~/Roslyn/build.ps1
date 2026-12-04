# Builds Hitbox.Code.Roslyn.dll: the facade in Facade/, merged with Roslyn and Roslyn's own
# dependencies into one assembly in which only the facade's types are public.
#
#   powershell -ExecutionPolicy Bypass -File build.ps1
#
# Needs the .NET SDK (6 or newer) on the PATH and access to nuget.org. Packages are restored
# exactly as recorded in the two packages.lock.json files, content hashes included, so a
# changed package fails the build instead of slipping in. The work is done in a temporary
# folder; nothing is left in the package but the DLL and its hash.
#
# Output: ../../Editor/CSharp.Roslyn/Plugins/Hitbox.Code.Roslyn.dll, or -Output <path>.

param(
    [string]$Output
)

$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$package = Resolve-Path (Join-Path $here '..\..')

if (-not $Output) {
    $Output = Join-Path $package 'Editor\CSharp.Roslyn\Plugins\Hitbox.Code.Roslyn.dll'
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET SDK is needed: dotnet was not found on the PATH.'
}

$work = Join-Path ([System.IO.Path]::GetTempPath()) ('HitboxCodeRoslyn-' + [System.Guid]::NewGuid().ToString('N'))
$packages = Join-Path $work 'packages'

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') failed with exit code $LASTEXITCODE." }
}

try {
    New-Item -ItemType Directory -Force $work | Out-Null
    Copy-Item -Recurse (Join-Path $here 'Facade') (Join-Path $work 'Facade')
    Copy-Item -Recurse (Join-Path $here 'Merge') (Join-Path $work 'Merge')

    $facadeProject = Join-Path $work 'Facade\Hitbox.Code.Roslyn.csproj'
    $mergeProject = Join-Path $work 'Merge\Merge.csproj'
    $built = Join-Path $work 'Facade\bin'

    Write-Host 'Restoring the pinned packages...'
    Invoke-Dotnet restore $facadeProject --locked-mode --packages $packages --nologo -v q
    Invoke-Dotnet restore $mergeProject --locked-mode --packages $packages --nologo -v q

    Write-Host 'Building the facade...'
    Invoke-Dotnet build $facadeProject -c Release --no-restore --nologo -v q -o $built

    $ilrepack = Join-Path $packages 'ilrepack\2.0.34\tools\ILRepack.exe'
    $reference = Join-Path $packages 'netstandard.library\2.0.3\build\netstandard2.0\ref'

    if (-not (Test-Path $ilrepack)) { throw "ILRepack was not found at $ilrepack." }

    # The facade goes first: the first assembly gives the result its identity and its
    # attributes, and /internalize leaves only its types public.
    $facade = Join-Path $built 'Hitbox.Code.Roslyn.dll'
    $others = Get-ChildItem $built -Filter '*.dll' | Where-Object { $_.Name -ne 'Hitbox.Code.Roslyn.dll' } | Sort-Object Name | ForEach-Object { $_.FullName }

    $names = ($others | ForEach-Object { Split-Path -Leaf $_ }) -join ', '
    Write-Host "Merging the facade with $names"

    $merged = Join-Path $work 'out\Hitbox.Code.Roslyn.dll'
    New-Item -ItemType Directory -Force (Split-Path -Parent $merged) | Out-Null

    & $ilrepack /internalize /ndebug "/out:$merged" "/lib:$reference" $facade @others
    if ($LASTEXITCODE -ne 0) { throw "ILRepack failed with exit code $LASTEXITCODE." }

    New-Item -ItemType Directory -Force (Split-Path -Parent $Output) | Out-Null
    Copy-Item -Force $merged $Output

    $hash = (Get-FileHash -Algorithm SHA256 $Output).Hash.ToLowerInvariant()
    Set-Content -Encoding ascii -Path (Join-Path $here 'Hitbox.Code.Roslyn.dll.sha256') -Value "$hash  Hitbox.Code.Roslyn.dll"

    Write-Host ''
    Write-Host "Wrote $Output"
    Write-Host "SHA-256 $hash"
}
finally {
    if (Test-Path $work) { Remove-Item -Recurse -Force $work }
}

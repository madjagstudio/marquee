# Compare captures from marquee sensors --primary-only --keys-only.
# Exit 0: no missing keys; 1: missing keys; 2: invalid input. Never edits either file.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string] $Expected,
    [Parameter(Mandatory = $true)][string] $Actual
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Read-HardwareKeys([string] $Path) {
    $keys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    # Default to strict UTF-8; BOM detection also reads Windows PowerShell's UTF-16 redirection.
    $encoding = New-Object System.Text.UTF8Encoding($false, $true)
    # Resolve relative paths against PowerShell's location, which can differ from the process working directory.
    $filePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $reader = [System.IO.StreamReader]::new($filePath, $encoding, $true)
    try {
        $lineNumber = 0
        while ($null -ne ($line = $reader.ReadLine())) {
            $lineNumber++
            $key = $line.Trim().Trim([char]0xFEFF).Trim()
            if ($key.Length -eq 0 -or $key.StartsWith('#', [StringComparison]::Ordinal)) { continue }
            if (-not [regex]::IsMatch($key, '\A(cpu|gpu|ram|fan)\.[A-Za-z0-9_.-]+\z')) {
                throw "Invalid hardware key in '${Path}' at line ${lineNumber}: $key"
            }
            [void] $keys.Add($key)
        }
    }
    finally { $reader.Dispose() }
    if ($keys.Count -eq 0) { throw "No hardware keys in '$Path'." }
    # Prevent PowerShell from enumerating the set and losing ordinal Contains semantics.
    return ,$keys
}

try {
    $expectedFile = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Expected))
    $actualFile = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Actual))
    if ([StringComparer]::OrdinalIgnoreCase.Equals($expectedFile, $actualFile)) {
        throw 'Expected and Actual must refer to different files.'
    }
    $expectedKeys = Read-HardwareKeys $Expected
    $actualKeys = Read-HardwareKeys $Actual
    [string[]] $missing = @($expectedKeys | Where-Object { -not $actualKeys.Contains($_) })
    [string[]] $added = @($actualKeys | Where-Object { -not $expectedKeys.Contains($_) })
    [Array]::Sort($missing, [StringComparer]::Ordinal)
    [Array]::Sort($added, [StringComparer]::Ordinal)
    foreach ($key in $missing) { Write-Output "Missing: $key" }
    foreach ($key in $added) { Write-Output "Added: $key" }
    if ($missing.Count -gt 0) { exit 1 }
    exit 0
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 2
}

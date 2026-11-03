# Standalone Windows PowerShell 5.1 fixtures; no modules or live sensors needed.
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$comparison = Join-Path $PSScriptRoot 'compare-hardware-keys.ps1'
$powershell = Join-Path $PSHOME 'powershell.exe'
$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$fixtureName = 'marquee-hardware-keys-' + [Guid]::NewGuid().ToString('N')
$fixtureRoot = Join-Path $tempParent $fixtureName
[void] [IO.Directory]::CreateDirectory($fixtureRoot)
$expectedPath = Join-Path $fixtureRoot 'expected keys.txt'
$actualPath = Join-Path $fixtureRoot 'actual keys.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false, $true)
$utf8Bom = New-Object System.Text.UTF8Encoding($true, $true)
$utf16 = New-Object System.Text.UnicodeEncoding($false, $true, $true)
$utf16BigEndian = New-Object System.Text.UnicodeEncoding($true, $true, $true)
$script:checks = 0

function Write-Fixtures([string] $ExpectedText, [string] $ActualText,
    [Text.Encoding] $ExpectedEncoding = $utf8, [Text.Encoding] $ActualEncoding = $utf8) {
    [IO.File]::WriteAllText($expectedPath, $ExpectedText, $ExpectedEncoding)
    [IO.File]::WriteAllText($actualPath, $ActualText, $ActualEncoding)
}

function Assert-Comparison([string] $Name, [int] $ExitCode, [string[]] $Lines = @(), [string] $Culture = '',
    [switch] $RelativePaths, [string] $ActualArgument = $actualPath, [switch] $LockActual) {
    $expectedExisted = [IO.File]::Exists($expectedPath)
    $before = if ($expectedExisted) { [Convert]::ToBase64String([IO.File]::ReadAllBytes($expectedPath)) } else { '' }
    $actualExisted = [IO.File]::Exists($actualPath)
    $actualBefore = if ($actualExisted) { [Convert]::ToBase64String([IO.File]::ReadAllBytes($actualPath)) } else { '' }
    $locked = $null
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = New-Object System.Diagnostics.ProcessStartInfo
    $process.StartInfo.FileName = $powershell
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.RedirectStandardError = $true
    if ($Culture.Length -eq 0 -and -not $RelativePaths) {
        $process.StartInfo.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Expected "{1}" -Actual "{2}"' -f $comparison, $expectedPath, $ActualArgument
    }
    else {
        # Test culture-independent ordering in the child, not just in this parent process.
        if ($Culture.Length -eq 0) { $Culture = 'en-US' }
        $childExpected = if ($RelativePaths) { [IO.Path]::GetFileName($expectedPath) } else { $expectedPath }
        $childActual = if ($RelativePaths) { [IO.Path]::GetFileName($ActualArgument) } else { $ActualArgument }
        $command = "[Threading.Thread]::CurrentThread.CurrentCulture = [Globalization.CultureInfo]::GetCultureInfo('{0}'); & '{1}' -Expected '{2}' -Actual '{3}'; exit `$LASTEXITCODE" -f `
            $Culture.Replace("'", "''"), $comparison.Replace("'", "''"), $childExpected.Replace("'", "''"), $childActual.Replace("'", "''")
        if ($RelativePaths) { $command = ("Set-Location -LiteralPath '{0}'; " -f $fixtureRoot.Replace("'", "''")) + $command }
        $command = "`$ProgressPreference = 'SilentlyContinue'; " + $command
        $process.StartInfo.Arguments = '-NoProfile -ExecutionPolicy Bypass -EncodedCommand ' + [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    }
    try {
        if ($LockActual) { $locked = [IO.File]::Open($actualPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None) }
        [void] $process.Start()
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $stdout = $stdoutTask.Result
        $stderr = $stderrTask.Result
        $wanted = if ($Lines.Count -gt 0) { ($Lines -join [Environment]::NewLine) + [Environment]::NewLine } else { '' }
        if ($process.ExitCode -ne $ExitCode -or $stdout -cne $wanted) {
            throw "${Name}: expected exit $ExitCode and stdout [$wanted]; got exit $($process.ExitCode), stdout [$stdout], stderr [$stderr]."
        }
        if (($ExitCode -eq 2) -eq [string]::IsNullOrWhiteSpace($stderr)) {
            throw "${Name}: unexpected stderr [$stderr]."
        }
        $script:checks++
    }
    finally {
        if ($null -ne $locked) { $locked.Dispose() }
        $process.Dispose()
        if ($expectedExisted -ne [IO.File]::Exists($expectedPath)) { throw "${Name}: expected file existence changed." }
        if ($expectedExisted -and $before -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes($expectedPath))) {
            throw "${Name}: expected file bytes changed."
        }
        if ($actualExisted -ne [IO.File]::Exists($actualPath)) { throw "${Name}: actual file existence changed." }
        if ($actualExisted -and $actualBefore -cne [Convert]::ToBase64String([IO.File]::ReadAllBytes($actualPath))) {
            throw "${Name}: actual file bytes changed."
        }
    }
}

try {
    Write-Fixtures "gpu.load`ngpu.temp`n" "gpu.load`ngpu.temp`n"
    Assert-Comparison 'equal' 0
    Assert-Comparison 'relative paths after Set-Location' 0 -RelativePaths
    Assert-Comparison 'same file' 2 -ActualArgument $expectedPath
    Assert-Comparison 'same file with path casing' 2 -ActualArgument $expectedPath.ToUpperInvariant()
    Assert-Comparison 'same file through dot path' 2 -ActualArgument (Join-Path $fixtureRoot './expected keys.txt')
    Assert-Comparison 'same file relative path' 2 -ActualArgument $expectedPath -RelativePaths

    Write-Fixtures " # owner capture`r`n`r`ngpu.temp`r`ngpu.load`r`ngpu.temp`r`n" ''
    [IO.File]::WriteAllText($actualPath, ([string][char]0xFEFF + " gpu.load `r`ngpu.temp`r`n # comment`r`ngpu.load`r`n"), $utf8Bom)
    Assert-Comparison 'reordered duplicates comments BOM whitespace CRLF' 0

    foreach ($encoding in @($utf8, $utf8Bom, $utf16, $utf16BigEndian)) {
        Write-Fixtures "gpu.load`ngpu.temp`n" "gpu.load`r`ngpu.temp`r`n" $encoding $encoding
        Assert-Comparison ('encoding ' + $encoding.WebName + ' BOM ' + $encoding.GetPreamble().Length) 0
    }
    Write-Fixtures "gpu.load`ngpu.temp`n" "gpu.load`r`ngpu.temp`r`n" $utf8 $utf16
    Assert-Comparison 'UTF-8 baseline and UTF-16 redirected capture' 0

    Write-Fixtures "gpu.load`ngpu.temp`n" "gpu.clock`ngpu.load`ngpu.temp`n"
    Assert-Comparison 'additions only' 0 @('Added: gpu.clock')
    Write-Fixtures "gpu.load`ngpu.temp`n" "gpu.load`n"
    Assert-Comparison 'contract missing gpu.temp' 1 @('Missing: gpu.temp')
    Write-Fixtures "gpu.load`ngpu.temp`n" "gpu.load`ngpu.clock`n"
    Assert-Comparison 'contract addition does not hide missing gpu.temp' 1 @('Missing: gpu.temp', 'Added: gpu.clock')
    Write-Fixtures "gpu.temp`n" "gpu.Temp`n"
    Assert-Comparison 'case-sensitive membership' 1 @('Missing: gpu.temp', 'Added: gpu.Temp')

    foreach ($culture in @('en-US', 'tr-TR', 'sv-SE')) {
        Write-Fixtures "gpu.z`ngpu.a`ngpu.Z`ngpu.A`n" "cpu.z`ncpu.a`ncpu.Z`ncpu.A`n"
        Assert-Comparison "ordinal order $culture" 1 @('Missing: gpu.A', 'Missing: gpu.Z', 'Missing: gpu.a', 'Missing: gpu.z',
            'Added: cpu.A', 'Added: cpu.Z', 'Added: cpu.a', 'Added: cpu.z') $culture
    }
    Write-Fixtures "cpu.core_1.clock-MHz`nram.used`nfan.1.rpm`n" "fan.1.rpm`ncpu.core_1.clock-MHz`nram.used`n"
    Assert-Comparison 'all hardware prefixes and allowed suffix characters' 0

    foreach ($bad in @('GPU.temp', 'gpu.', 'cpu', 'custom.value', 'agent.load', 'gpu.temp 42', 'gpu.temp/clock',
        ('gpu.t' + [char]0x00E9 + 'mp'), '[12:00:00] HWiNFO fallback: gpu.temp', '$(Write-Output gpu.temp)')) {
        Write-Fixtures "gpu.load`n" "gpu.load`n$bad`n"
        Assert-Comparison "invalid actual: $bad" 2
        Write-Fixtures "gpu.load`n$bad`n" "gpu.load`n"
        Assert-Comparison "invalid expected: $bad" 2
    }
    Write-Fixtures '' "gpu.load`n"
    Assert-Comparison 'empty expected' 2
    Write-Fixtures "gpu.load`n" "# no readings`r`n `r`n"
    Assert-Comparison 'empty actual after comments' 2
    Write-Fixtures "gpu.load`n" ''
    Assert-Comparison 'empty actual' 2
    Write-Fixtures "# no baseline`n" "gpu.load`n"
    Assert-Comparison 'empty expected after comments' 2
    [IO.File]::Delete($expectedPath)
    Assert-Comparison 'missing expected' 2
    Write-Fixtures "gpu.load`n" "gpu.load`n"
    [IO.File]::Delete($actualPath)
    Assert-Comparison 'missing actual' 2

    Write-Fixtures "gpu.load`n" "gpu.load`n"
    [IO.File]::WriteAllBytes($actualPath, [byte[]]@(0xFF, 0xFF, 0xFF))
    Assert-Comparison 'invalid UTF-8' 2

    Write-Fixtures "gpu.load`n" "gpu.load`n"
    Assert-Comparison 'unreadable locked input' 2 -LockActual
    Write-Output "Passed $script:checks hardware-key comparison fixtures."
}
finally {
    # Only remove the unique fixture directory created above, after verifying its absolute location.
    $resolvedFixture = [IO.Path]::GetFullPath($fixtureRoot)
    if ([IO.Path]::GetDirectoryName($resolvedFixture) -cne $tempParent -or
        [IO.Path]::GetFileName($resolvedFixture) -cne $fixtureName -or
        -not $fixtureName.StartsWith('marquee-hardware-keys-', [StringComparison]::Ordinal)) {
        throw "Refusing to remove unexpected fixture directory: $resolvedFixture"
    }
    Remove-Item -LiteralPath $resolvedFixture -Recurse -Force
}

param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
)

$ErrorActionPreference = 'Stop'
$failures = New-Object System.Collections.Generic.List[string]

function Add-Failure([string]$msg) {
    [void]$failures.Add($msg)
    Write-Host "  [FAIL] $msg" -ForegroundColor Red
}

function Strip-CommentsAndStrings([string]$src) {
    # Preserve newlines so line-number reporting stays exact
    $sb = New-Object System.Text.StringBuilder($src.Length)
    $n = $src.Length
    $i = 0
    while ($i -lt $n) {
        $c = $src[$i]
        $next = if ($i + 1 -lt $n) { $src[$i + 1] } else { [char]0 }

        # Line comment //
        if ($c -eq '/' -and $next -eq '/') {
            $i += 2
            while ($i -lt $n -and $src[$i] -ne "`n") { $i++ }
            continue
        }
        # Block comment /* ... */
        if ($c -eq '/' -and $next -eq '*') {
            $i += 2
            while ($i -lt $n) {
                if ($src[$i] -eq "`n") { [void]$sb.Append("`n") }
                if ($src[$i] -eq '*' -and ($i + 1 -lt $n) -and $src[$i + 1] -eq '/') {
                    $i += 2
                    break
                }
                $i++
            }
            continue
        }
        # String literal "..."
        if ($c -eq '"') {
            [void]$sb.Append(' ')
            $i++
            while ($i -lt $n) {
                if ($src[$i] -eq '\' -and ($i + 1 -lt $n)) {
                    $i += 2
                    continue
                }
                if ($src[$i] -eq '"') {
                    $i++
                    break
                }
                if ($src[$i] -eq "`n") { [void]$sb.Append("`n") }
                $i++
            }
            continue
        }

        [void]$sb.Append($c)
        $i++
    }
    return $sb.ToString()
}

function Test-UnrollBreakSafety([string]$cleanSrc, [string]$fileName) {
    # Tokenize relevant keywords and braces to detect:
    # 1. Dynamic `break;` targeting an `[unroll]` loop (FXC X3511), while allowing `break;` inside nested `switch` or non-unrolled loops.
    # 2. `continue;` directly inside a `switch` block (FXC X3708), while allowing `continue;` inside a nested loop within a `switch`.
    $pattern = '\[\s*unroll(?:\s*\([^)]*\))?\s*\]|\b(?:for|while|do|switch|break|continue)\b|[{}]'
    $matches = [regex]::Matches($cleanSrc, $pattern)

    $pendingUnroll = $false
    $pendingKind = $null      # 'unroll_loop', 'loop', 'switch', or $null
    $braceStack = New-Object System.Collections.Generic.Stack[string]

    foreach ($m in $matches) {
        $tok = $m.Value
        if ($tok -match '^\[') {
            $pendingUnroll = $true
            continue
        }
        if ($tok -eq 'for' -or $tok -eq 'while' -or $tok -eq 'do') {
            $pendingKind = if ($pendingUnroll) { 'unroll_loop' } else { 'loop' }
            $pendingUnroll = $false
            continue
        }
        if ($tok -eq 'switch') {
            $pendingKind = 'switch'
            $pendingUnroll = $false
            continue
        }
        if ($tok -eq '{') {
            $tag = if ($null -ne $pendingKind) { $pendingKind } else { 'block' }
            $braceStack.Push($tag)
            $pendingKind = $null
            $pendingUnroll = $false
            continue
        }
        if ($tok -eq '}') {
            if ($braceStack.Count -gt 0) { [void]$braceStack.Pop() }
            $pendingKind = $null
            continue
        }
        if ($tok -eq 'break') {
            # Find innermost enclosing loop/switch target
            foreach ($frame in $braceStack.ToArray()) {
                if ($frame -eq 'switch' -or $frame -eq 'loop') {
                    break
                }
                if ($frame -eq 'unroll_loop') {
                    $lineNo = ($cleanSrc.Substring(0, $m.Index) -split "`n").Count
                    Add-Failure "${fileName}:L${lineNo} contains 'break;' inside an [unroll] loop (triggers FXC X3511)."
                    break
                }
            }
        }
        if ($tok -eq 'continue') {
            # FXC X3708: `continue;` cannot jump out of a `switch` block
            foreach ($frame in $braceStack.ToArray()) {
                if ($frame -eq 'loop' -or $frame -eq 'unroll_loop') {
                    break
                }
                if ($frame -eq 'switch') {
                    $lineNo = ($cleanSrc.Substring(0, $m.Index) -split "`n").Count
                    Add-Failure "${fileName}:L${lineNo} contains 'continue;' inside a 'switch' block (triggers FXC X3708)."
                    break
                }
            }
        }
    }
}

Write-Host "=== Lumia Studio Shader & Bundle Verification ===" -ForegroundColor Cyan

$shadersDir = Join-Path $RepoRoot "Shaders"
$shaderFiles = Get-ChildItem -Path $shadersDir -Filter "*.fx" | Sort-Object Name
if ($shaderFiles.Count -eq 0) {
    Add-Failure "No .fx shaders found in $shadersDir"
}

$shaderNames = @()
foreach ($sf in $shaderFiles) {
    $shaderNames += $sf.Name
    $raw = [System.IO.File]::ReadAllText($sf.FullName)
    $clean = Strip-CommentsAndStrings $raw

    # 1. Brace {} and Paren () balance
    $braceDepth = 0
    $parenDepth = 0
    $lineNo = 1
    $negBraceReported = $false
    $negParenReported = $false
    for ($i = 0; $i -lt $clean.Length; $i++) {
        $ch = $clean[$i]
        if ($ch -eq "`n") { $lineNo++; continue }
        if ($ch -eq '{') { $braceDepth++ }
        elseif ($ch -eq '}') {
            $braceDepth--
            if ($braceDepth -lt 0 -and -not $negBraceReported) {
                Add-Failure "$($sf.Name):L${lineNo} unexpected closing '}' (brace depth < 0)."
                $negBraceReported = $true
            }
        }
        elseif ($ch -eq '(') { $parenDepth++ }
        elseif ($ch -eq ')') {
            $parenDepth--
            if ($parenDepth -lt 0 -and -not $negParenReported) {
                Add-Failure "$($sf.Name):L${lineNo} unexpected closing ')' (paren depth < 0)."
                $negParenReported = $true
            }
        }
    }
    if ($braceDepth -ne 0) { Add-Failure "$($sf.Name) unbalanced braces '{}' (final depth: $braceDepth)." }
    if ($parenDepth -ne 0) { Add-Failure "$($sf.Name) unbalanced parentheses '()' (final depth: $parenDepth)." }

    # 2. FXC X3511 guard: dynamic break inside [unroll]
    Test-UnrollBreakSafety $clean $sf.Name

    # 3. Portability guard: ban sincos(), R11G11B10F, and BUFFER_ASPECT_RATIO
    $sincosMatches = [regex]::Matches($clean, '\bsincos\s*\(')
    foreach ($sm in $sincosMatches) {
        $ln = ($clean.Substring(0, $sm.Index) -split "`n").Count
        Add-Failure "$($sf.Name):L${ln} uses 'sincos(...)' (use sin()/cos() for ReShade/GShade portability)."
    }

    $r11Matches = [regex]::Matches($clean, '\bR11G11B10F\b')
    foreach ($rm in $r11Matches) {
        $ln = ($clean.Substring(0, $rm.Index) -split "`n").Count
        Add-Failure "$($sf.Name):L${ln} uses 'R11G11B10F' (use RGBA16F for ReShade 5.x/6.x & GShade compatibility)."
    }

    $arMatches = [regex]::Matches($clean, '\bBUFFER_ASPECT_RATIO\b')
    foreach ($am in $arMatches) {
        $ln = ($clean.Substring(0, $am.Index) -split "`n").Count
        Add-Failure "$($sf.Name):L${ln} uses 'BUFFER_ASPECT_RATIO' (use (float(BUFFER_WIDTH) * BUFFER_RCP_HEIGHT) for older ReShade.fxh compatibility)."
    }

    # ReShade FX treats `discard;` as a block terminator, so a `return` in the same block triggers `error: unreachable code`
    $discardRetMatches = [regex]::Matches($clean, '[\{\;]\s*discard\s*;\s*return\b')
    foreach ($dm in $discardRetMatches) {
        $ln = ($clean.Substring(0, $dm.Index) -split "`n").Count
        Add-Failure "$($sf.Name):L${ln} has 'return' after 'discard;' in the same block (triggers ReShade FX 'unreachable code' error)."
    }

    # 4. Technique presence
    if ($clean -notmatch '\btechnique\s+[A-Za-z_][A-Za-z0-9_]*') {
        Add-Failure "$($sf.Name) has no 'technique' declaration."
    }

    Write-Host "  [OK] $($sf.Name) checked ($(([regex]::Matches($raw, "`n").Count) + 1) lines)" -ForegroundColor Green
}

# 5. Cross-file registration checks
Write-Host "`n--- Cross-File Bundle & Preset Sync Checks ---" -ForegroundColor Cyan

$csprojPath = Join-Path $RepoRoot "LumiaStudio\LumiaStudio.csproj"
$csprojText = [System.IO.File]::ReadAllText($csprojPath)
foreach ($name in $shaderNames) {
    if ($csprojText -notmatch [regex]::Escape("BundledShaders\$name")) {
        Add-Failure "LumiaStudio.csproj is missing BundledShaders\$name."
    }
}

$presetPaths = @(
    (Join-Path $RepoRoot "Presets\Dalamud_Master_Base\LumiaStudio_Master.ini")
)
foreach ($pp in $presetPaths) {
    $pName = Split-Path $pp -Leaf
    if (-not (Test-Path $pp)) {
        Add-Failure "Missing Master Preset: $pName"
        continue
    }
    $lines = [System.IO.File]::ReadAllLines($pp)
    $techLine = ($lines | Where-Object { $_ -like 'Techniques=*' } | Select-Object -First 1)
    $sortLine = ($lines | Where-Object { $_ -like 'TechniqueSorting=*' } | Select-Object -First 1)
    foreach ($name in $shaderNames) {
        if (-not $techLine -or $techLine -notmatch [regex]::Escape("@$name")) {
            Add-Failure "$pName Techniques= is missing @$name."
        }
        if (-not $sortLine -or $sortLine -notmatch [regex]::Escape("@$name")) {
            Add-Failure "$pName TechniqueSorting= is missing @$name."
        }
    }
    Write-Host "  [OK] $pName contains all $($shaderNames.Count) shaders in Techniques & TechniqueSorting" -ForegroundColor Green
}

# 6. Exact bit-index order sync between ShaderInstaller.cs (CoreShaderFiles) and PresentStatus.hpp (kCoreEffectNames)
$installerText = [System.IO.File]::ReadAllText((Join-Path $RepoRoot "LumiaStudio\Core\ShaderInstaller.cs"))
$presentText   = [System.IO.File]::ReadAllText((Join-Path $RepoRoot "Bridge\Channels\PresentStatus.hpp"))

$instBlock = [regex]::Match($installerText, 'CoreShaderFiles\s*=\s*\[(?<body>[^\]]+)\]')
$presBlock = [regex]::Match($presentText, 'kCoreEffectNames\s*\[\s*\d*\s*\]\s*=\s*\{(?<body>[^\}]+)\}')

if (-not $instBlock.Success) {
    Add-Failure "Could not locate CoreShaderFiles in ShaderInstaller.cs."
}
if (-not $presBlock.Success) {
    Add-Failure "Could not locate kCoreEffectNames in PresentStatus.hpp."
}
if ($instBlock.Success -and $presBlock.Success) {
    $instList = @([regex]::Matches($instBlock.Groups['body'].Value, '"(Lumia_[A-Za-z0-9_]+\.fx)"') | ForEach-Object { $_.Groups[1].Value })
    $presList = @([regex]::Matches($presBlock.Groups['body'].Value, '"(Lumia_[A-Za-z0-9_]+\.fx)"') | ForEach-Object { $_.Groups[1].Value })

    if ($instList.Count -ne $presList.Count) {
        Add-Failure "Shader list length mismatch: ShaderInstaller.CoreShaderFiles ($($instList.Count)) vs PresentStatus.kCoreEffectNames ($($presList.Count))."
    } else {
        for ($idx = 0; $idx -lt $instList.Count; $idx++) {
            if ($instList[$idx] -ne $presList[$idx]) {
                Add-Failure "Bit-index [$idx] mismatch: ShaderInstaller='$($instList[$idx])' vs PresentStatus='$($presList[$idx])'."
            }
        }
    }
    foreach ($name in $shaderNames) {
        if ($instList -notcontains $name) { Add-Failure "ShaderInstaller.CoreShaderFiles is missing $name." }
        if ($presList -notcontains $name) { Add-Failure "PresentStatus.kCoreEffectNames is missing $name." }
    }
    if ($failures.Count -eq 0) {
        Write-Host "  [OK] CoreShaderFiles & kCoreEffectNames bit-index order matches 100% ($($instList.Count) shaders)" -ForegroundColor Green
    }
}

# 7. Version metadata sync check (Directory.Build.props <-> LumiaStudio.json <-> BridgeVersion.hpp)
Write-Host "`n--- Version Metadata Sync Check ---" -ForegroundColor Cyan
$propsPath   = Join-Path $RepoRoot "Directory.Build.props"
$jsonPath    = Join-Path $RepoRoot "LumiaStudio\LumiaStudio.json"
$brgVerPath  = Join-Path $RepoRoot "Bridge\Core\BridgeVersion.hpp"

$propsVer  = if (Test-Path $propsPath)  { ([regex]::Match([System.IO.File]::ReadAllText($propsPath),  '<LumiaVersion>([^<]+)</LumiaVersion>')).Groups[1].Value.Trim() } else { "" }
$jsonVer   = if (Test-Path $jsonPath)   { ([regex]::Match([System.IO.File]::ReadAllText($jsonPath),   '"AssemblyVersion"\s*:\s*"([^"]+)"')).Groups[1].Value.Trim() } else { "" }
$bridgeVer = if (Test-Path $brgVerPath) { ([regex]::Match([System.IO.File]::ReadAllText($brgVerPath), '#define\s+LUMIA_VERSION_STR\s+"([^"]+)"')).Groups[1].Value.Trim() } else { "" }

if ([string]::IsNullOrWhiteSpace($propsVer))  { Add-Failure "Missing <LumiaVersion> in Directory.Build.props." }
if ([string]::IsNullOrWhiteSpace($jsonVer))   { Add-Failure "Missing AssemblyVersion in LumiaStudio.json." }
if ([string]::IsNullOrWhiteSpace($bridgeVer)) { Add-Failure "Missing LUMIA_VERSION_STR in Bridge/Core/BridgeVersion.hpp." }

if ($propsVer -and $jsonVer -and $bridgeVer) {
    $expectedAsmVer = "$propsVer.0"
    if ($propsVer -ne $bridgeVer) {
        Add-Failure "Version mismatch: Directory.Build.props='$propsVer' vs BridgeVersion.hpp='$bridgeVer'."
    }
    if ($jsonVer -ne $expectedAsmVer) {
        Add-Failure "Version mismatch: Directory.Build.props='$propsVer' (expected AssemblyVersion='$expectedAsmVer') vs LumiaStudio.json='$jsonVer'."
    }
    if ($propsVer -eq $bridgeVer -and $jsonVer -eq $expectedAsmVer) {
        Write-Host "  [OK] Version metadata synced: v$propsVer (Props / BridgeVersion.hpp / LumiaStudio.json)" -ForegroundColor Green
    }
}

Write-Host ""
if ($failures.Count -gt 0) {
    Write-Host "Shader verification FAILED with $($failures.Count) issue(s)." -ForegroundColor Red
    exit 1
}

Write-Host "All shader, bundle & version verification checks PASSED ($($shaderNames.Count) shaders, v$propsVer)." -ForegroundColor Green
exit 0

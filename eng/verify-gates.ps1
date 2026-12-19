<#
.SYNOPSIS
    Verifies automated phased migration and release gates (Phases 0..6) for IntoChat OS.
.PARAMETER Phase
    Target migration phase (0..6). Higher phases include all lower-phase checks.
.PARAMETER SkipBuilds
    Skip slow compiler, analyzer, formatter, and test runner invocations (runs fast static gates only).
#>
[CmdletBinding()]
param(
    [ValidateRange(0, 6)]
    [int]$Phase = 0,
    [switch]$SkipBuilds
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$failures = [System.Collections.Generic.List[string]]::new()

function Add-Check {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][bool]$Passed,
        [Parameter(Mandatory = $true)][string]$Detail
    )
    if ($Passed) {
        Write-Host "[PASS] $Name -- $Detail" -ForegroundColor Green
    } else {
        Write-Host "[FAIL] $Name -- $Detail" -ForegroundColor Red
        $failures.Add("${Name}: ${Detail}")
    }
}

function Add-HygieneMetric {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][int]$Count,
        [Parameter(Mandatory = $true)][string]$Detail,
        [Parameter(Mandatory = $true)][bool]$Blocking
    )
    if ($Blocking) {
        Add-Check $Name ($Count -eq 0) $Detail
    } else {
        Write-Host "[INFO] $Name -- $Detail" -ForegroundColor DarkCyan
    }
}

Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

public sealed class HygieneStats
{
    public int CsFilesScanned;
    public int DartFilesScanned;
    public int CommentLines;
    public int CsCommentLines;
    public int DartCommentLines;
    public int CsFilesOver250;
    public int CsFilesOver350;
    public int DartFilesOver350;
    public int DartLibOver350;
    public int DartTestOver350;
    public int MethodsOver30;
    public int PragmaWarningDisable;
    public int SuppressMessageAttr;
    public int NullableDisable;
    public int DartIgnoreDirectives;
    public List<string> SampleOver250Cs = new();
    public List<string> SampleOver350Cs = new();
    public List<string> SampleOver350Dart = new();
    public List<string> SampleMethods = new();
}

public sealed class TestSymbolIndex
{
    public HashSet<string> Namespaces = new(StringComparer.Ordinal);
    public HashSet<string> ClassNames = new(StringComparer.Ordinal);
}

public static class GateScanner
{
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "artifacts", "obj", "bin", ".dart_tool", "build", ".git", "node_modules", "ephemeral", ".symlinks", ".plugin_symlinks"
    };

    private static readonly Regex PragmaDisableRx = new(@"^\s*#\s*pragma\s+warning\s+disable\b", RegexOptions.Compiled);
    private static readonly Regex NullableDisableRx = new(@"^\s*#\s*nullable\s+disable\b", RegexOptions.Compiled);
    private static readonly Regex SuppressMsgRx = new(@"(?<!Unconditional)SuppressMessage(?:Attribute)?\b", RegexOptions.Compiled);
    private static readonly Regex DartIgnoreRx = new(@"//\s*ignore(?:_for_file)?\s*:", RegexOptions.Compiled);
    private static readonly Regex NonMethodStartRx = new(
        @"^(?:if|else|for|foreach|while|do|switch|catch|using|lock|fixed|checked|unchecked|try|finally|return|yield|await|throw|new|case|default|namespace|class|struct|interface|enum|record|mixin|extension)\b",
        RegexOptions.Compiled);
    private static readonly Regex NonMethodAnywhereRx = new(@"\b(?:namespace|class|struct|interface|enum|record|mixin|extension|catch)\b", RegexOptions.Compiled);
    private static readonly Regex NewExprRx = new(@"(?:^|[=:(,\s])new\b", RegexOptions.Compiled);

    public static HygieneStats ScanHygiene(string repoRoot)
    {
        var csFiles = new List<string>();
        var dartFiles = new List<string>();
        var stack = new Stack<string>();
        stack.Push(repoRoot);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if (!SkipDirs.Contains(Path.GetFileName(sub)))
                {
                    stack.Push(sub);
                }
            }
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) csFiles.Add(file);
                else if (file.EndsWith(".dart", StringComparison.OrdinalIgnoreCase)) dartFiles.Add(file);
            }
        }

        var stats = new HygieneStats();
        var csOver250List = new ConcurrentBag<string>();
        var csOver350List = new ConcurrentBag<string>();
        var dartOver350List = new ConcurrentBag<string>();
        var methodSampleList = new ConcurrentBag<string>();
        var lockObj = new object();

        Parallel.ForEach(csFiles, file =>
        {
            var rel = file.Substring(repoRoot.Length + 1).Replace('\\', '/');
            if (IsExemptCsAll(rel)) return;
            var payloadOnly = string.Equals(Path.GetFileName(rel), "ScreenAnalyzerFacts.cs", StringComparison.OrdinalIgnoreCase);
            var text = File.ReadAllText(file);
            var r = AnalyzeSource(text, isDart: false, skipCommentAndSuppress: payloadOnly);
            lock (lockObj)
            {
                stats.CsFilesScanned++;
                stats.CommentLines += r.CommentLines;
                stats.CsCommentLines += r.CommentLines;
                if (r.LineCount > 250)
                {
                    stats.CsFilesOver250++;
                    if (csOver250List.Count < 8) csOver250List.Add($"{rel} ({r.LineCount})");
                }
                if (r.LineCount > 350)
                {
                    stats.CsFilesOver350++;
                    if (csOver350List.Count < 8) csOver350List.Add($"{rel} ({r.LineCount})");
                }
                stats.MethodsOver30 += r.MethodsOver30;
                stats.PragmaWarningDisable += r.PragmaDisable;
                stats.SuppressMessageAttr += r.SuppressMsg;
                stats.NullableDisable += r.NullableDisable;
            }
            if (r.SampleMethod != null && methodSampleList.Count < 8)
            {
                methodSampleList.Add($"{rel}:{r.SampleMethod}");
            }
        });

        Parallel.ForEach(dartFiles, file =>
        {
            var rel = file.Substring(repoRoot.Length + 1).Replace('\\', '/');
            if (IsExemptDartAll(rel)) return;
            var text = File.ReadAllText(file);
            var r = AnalyzeSource(text, isDart: true, skipCommentAndSuppress: false);
            var inUiLib = rel.StartsWith("ui/lib/", StringComparison.OrdinalIgnoreCase);
            var inUiTest = rel.StartsWith("ui/test/", StringComparison.OrdinalIgnoreCase);
            lock (lockObj)
            {
                stats.DartFilesScanned++;
                stats.CommentLines += r.CommentLines;
                stats.DartCommentLines += r.CommentLines;
                if ((inUiLib || inUiTest) && r.LineCount > 350)
                {
                    stats.DartFilesOver350++;
                    if (inUiLib) stats.DartLibOver350++;
                    if (inUiTest) stats.DartTestOver350++;
                    if (dartOver350List.Count < 8) dartOver350List.Add($"{rel} ({r.LineCount})");
                }
                stats.MethodsOver30 += r.MethodsOver30;
                stats.DartIgnoreDirectives += r.DartIgnores;
            }
            if (r.SampleMethod != null && methodSampleList.Count < 8)
            {
                methodSampleList.Add($"{rel}:{r.SampleMethod}");
            }
        });

        stats.SampleOver250Cs.AddRange(csOver250List);
        stats.SampleOver350Cs.AddRange(csOver350List);
        stats.SampleOver350Dart.AddRange(dartOver350List);
        stats.SampleMethods.AddRange(methodSampleList);
        return stats;
    }

    private static readonly Regex NsDeclRx = new(@"^\s*namespace\s+([A-Za-z0-9_.]+)\s*[;{]", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex TypeDeclSymRx = new(@"^\s*(?:public|internal|sealed|abstract|partial|static|\s)*\b(?:class|record|struct)\s+([A-Za-z0-9_]+)", RegexOptions.Compiled | RegexOptions.Multiline);

    public static TestSymbolIndex CollectTestSymbols(string testsRoot)
    {
        var files = new List<string>();
        var stack = new Stack<string>();
        stack.Push(testsRoot);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if (!SkipDirs.Contains(Path.GetFileName(sub))) stack.Push(sub);
            }
            foreach (var f in Directory.EnumerateFiles(dir, "*.cs")) files.Add(f);
        }

        var nsBag = new ConcurrentBag<string>();
        var clsBag = new ConcurrentBag<string>();
        Parallel.ForEach(files, f =>
        {
            var src = File.ReadAllText(f);
            string fileNs = string.Empty;
            var nm = NsDeclRx.Match(src);
            if (nm.Success)
            {
                fileNs = nm.Groups[1].Value;
                nsBag.Add(fileNs);
            }
            foreach (Match tm in TypeDeclSymRx.Matches(src))
            {
                var cls = tm.Groups[1].Value;
                clsBag.Add(cls);
                if (fileNs.Length > 0) clsBag.Add(fileNs + "." + cls);
            }
        });

        var index = new TestSymbolIndex();
        foreach (var n in nsBag) index.Namespaces.Add(n);
        foreach (var c in clsBag) index.ClassNames.Add(c);
        return index;
    }

    private static bool IsExemptCsAll(string rel)
    {
        if (rel.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith(".feature.cs", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (rel.StartsWith("Features/Experiences/", StringComparison.OrdinalIgnoreCase) ||
            rel.IndexOf("/Features/Experiences/", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }
        var featIdx = rel.IndexOf("/Features/", StringComparison.OrdinalIgnoreCase);
        var from = featIdx >= 0 ? featIdx + "/Features/".Length
                 : rel.StartsWith("Features/", StringComparison.OrdinalIgnoreCase) ? "Features/".Length : -1;
        if (from >= 0 && rel.IndexOf("/Scripts/", from, StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }
        return false;
    }

    private static bool IsExemptDartAll(string rel)
    {
        if (rel.EndsWith(".g.dart", StringComparison.OrdinalIgnoreCase)) return true;
        var name = Path.GetFileName(rel);
        return name.IndexOf(".pb", StringComparison.OrdinalIgnoreCase) >= 0 &&
               name.EndsWith(".dart", StringComparison.OrdinalIgnoreCase);
    }

    private struct FileResult
    {
        public int LineCount;
        public int CommentLines;
        public int MethodsOver30;
        public int PragmaDisable;
        public int SuppressMsg;
        public int NullableDisable;
        public int DartIgnores;
        public string SampleMethod;
    }

    private static FileResult AnalyzeSource(string text, bool isDart, bool skipCommentAndSuppress)
    {
        var res = new FileResult();
        if (string.IsNullOrEmpty(text)) return res;

        int line = 1;
        int lastCommentLine = 0;
        bool inBlockComment = false;
        bool inString = false;
        bool inChar = false;
        bool inVerbatimCs = false;
        bool inRawDartSingle = false;
        int rawQuotes = 0;
        char stringDelim = '"';
        int braceDepth = 0;
        var methodStartByDepth = new Dictionary<int, int>();
        var header = new StringBuilder();
        var lineStart = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n')
            {
                if (inBlockComment && !skipCommentAndSuppress && lastCommentLine != line)
                {
                    res.CommentLines++;
                    lastCommentLine = line;
                }
                if (!isDart && !skipCommentAndSuppress && !inBlockComment && !inString && !inVerbatimCs && rawQuotes == 0)
                {
                    var lineSlice = text.Substring(lineStart, i - lineStart).TrimEnd('\r');
                    if (lineSlice.Contains("#pragma", StringComparison.Ordinal) && PragmaDisableRx.IsMatch(lineSlice)) res.PragmaDisable++;
                    if (lineSlice.Contains("#nullable", StringComparison.Ordinal) && NullableDisableRx.IsMatch(lineSlice)) res.NullableDisable++;
                }
                line++;
                lineStart = i + 1;
                if (inString && !inVerbatimCs && !inRawDartSingle && rawQuotes == 0) inString = false;
                if (inRawDartSingle) inRawDartSingle = false;
                if (inChar) inChar = false;
                continue;
            }

            if (inBlockComment)
            {
                if (!skipCommentAndSuppress && lastCommentLine != line)
                {
                    res.CommentLines++;
                    lastCommentLine = line;
                }
                if (c == '*' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                continue;
            }

            if (rawQuotes > 0)
            {
                if (isDart && c == '\\') { i++; continue; }
                if (c == stringDelim)
                {
                    int run = 1;
                    while (i + run < text.Length && text[i + run] == stringDelim && run < rawQuotes) run++;
                    if (run == rawQuotes)
                    {
                        i += run - 1;
                        rawQuotes = 0;
                    }
                }
                continue;
            }

            if (inRawDartSingle)
            {
                if (c == stringDelim) inRawDartSingle = false;
                continue;
            }

            if (inVerbatimCs)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { i++; }
                    else { inVerbatimCs = false; }
                }
                continue;
            }

            if (inString)
            {
                if (c == '\\') { i++; continue; }
                if (c == stringDelim) inString = false;
                continue;
            }

            if (inChar)
            {
                if (c == '\\') { i++; continue; }
                if (c == '\'') inChar = false;
                continue;
            }

            if (c == '/' && i + 1 < text.Length)
            {
                char n = text[i + 1];
                if (n == '/')
                {
                    if (!skipCommentAndSuppress)
                    {
                        if (lastCommentLine != line) { res.CommentLines++; lastCommentLine = line; }
                        if (isDart)
                        {
                            int eol = text.IndexOf('\n', i);
                            var commentSpan = eol < 0 ? text.Substring(i) : text.Substring(i, eol - i);
                            if (DartIgnoreRx.IsMatch(commentSpan)) res.DartIgnores++;
                        }
                    }
                    int nextNl = text.IndexOf('\n', i);
                    if (nextNl < 0) break;
                    i = nextNl - 1;
                    continue;
                }
                if (n == '*')
                {
                    inBlockComment = true;
                    if (!skipCommentAndSuppress && lastCommentLine != line) { res.CommentLines++; lastCommentLine = line; }
                    i++;
                    continue;
                }
            }

            if (!isDart && c == '@' && i + 1 < text.Length && text[i + 1] == '"')
            {
                inVerbatimCs = true;
                i++;
                continue;
            }
            if (!isDart && c == '$' && i + 1 < text.Length && text[i + 1] == '@' && i + 2 < text.Length && text[i + 2] == '"')
            {
                inVerbatimCs = true;
                i += 2;
                continue;
            }
            if (isDart && (c == 'r' || c == 'R') && i + 1 < text.Length && (text[i + 1] == '\'' || text[i + 1] == '"') && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))
            {
                char q = text[i + 1];
                if (i + 3 < text.Length && text[i + 2] == q && text[i + 3] == q) { rawQuotes = 3; stringDelim = q; i += 3; }
                else { inRawDartSingle = true; stringDelim = q; i++; }
                continue;
            }
            if (c == '"' || (isDart && c == '\''))
            {
                if (i + 2 < text.Length && text[i + 1] == c && text[i + 2] == c)
                {
                    int qcount = 3;
                    if (!isDart)
                    {
                        while (i + qcount < text.Length && text[i + qcount] == c) qcount++;
                    }
                    rawQuotes = qcount;
                    stringDelim = c;
                    i += qcount - 1;
                }
                else
                {
                    inString = true;
                    stringDelim = c;
                }
                continue;
            }
            if (!isDart && c == '\'')
            {
                inChar = true;
                continue;
            }

            if (!isDart && !skipCommentAndSuppress && c == '[')
            {
                int close = text.IndexOf(']', i + 1);
                if (close > i && close - i < 200)
                {
                    var attr = text.Substring(i + 1, close - i - 1);
                    if (attr.Contains("SuppressMessage", StringComparison.Ordinal) && SuppressMsgRx.IsMatch(attr))
                    {
                        res.SuppressMsg++;
                    }
                }
            }

            if (c == '{')
            {
                braceDepth++;
                var hdr = header.ToString().Trim();
                header.Clear();
                if (IsLikelyMethodHeader(hdr))
                {
                    methodStartByDepth[braceDepth] = line;
                }
            }
            else if (c == '}')
            {
                header.Clear();
                if (methodStartByDepth.TryGetValue(braceDepth, out int startLine))
                {
                    methodStartByDepth.Remove(braceDepth);
                    int span = line - startLine + 1;
                    if (span > 30)
                    {
                        res.MethodsOver30++;
                        if (res.SampleMethod == null) res.SampleMethod = $"{startLine}-{line} ({span}L)";
                    }
                }
                if (braceDepth > 0) braceDepth--;
            }
            else if (c == ';')
            {
                header.Clear();
            }
            else
            {
                if (header.Length < 400) header.Append(c == '\r' || c == '\n' ? ' ' : c);
            }
        }

        if (!text.EndsWith("\n"))
        {
            var lastSlice = text.Substring(lineStart).TrimEnd('\r');
            if (!isDart && !skipCommentAndSuppress && !inBlockComment)
            {
                if (lastSlice.Contains("#pragma", StringComparison.Ordinal) && PragmaDisableRx.IsMatch(lastSlice)) res.PragmaDisable++;
                if (lastSlice.Contains("#nullable", StringComparison.Ordinal) && NullableDisableRx.IsMatch(lastSlice)) res.NullableDisable++;
            }
            res.LineCount = line;
        }
        else
        {
            res.LineCount = line - 1;
        }

        return res;
    }

    private static bool IsLikelyMethodHeader(string hdr)
    {
        if (string.IsNullOrWhiteSpace(hdr)) return false;
        int openParen = hdr.IndexOf('(');
        int closeParen = hdr.LastIndexOf(')');
        if (openParen < 0 || closeParen < openParen) return false;
        if (hdr.Contains("=>", StringComparison.Ordinal)) return false;

        var s = hdr.TrimStart();
        while (s.StartsWith("[", StringComparison.Ordinal) || s.StartsWith("@", StringComparison.Ordinal))
        {
            if (s.StartsWith("[", StringComparison.Ordinal))
            {
                int end = s.IndexOf(']');
                if (end < 0) break;
                s = s.Substring(end + 1).TrimStart();
            }
            else
            {
                int sp = s.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                if (sp < 0) break;
                s = s.Substring(sp + 1).TrimStart();
            }
        }
        if (string.IsNullOrEmpty(s)) return false;
        if (NonMethodStartRx.IsMatch(s)) return false;
        if (NonMethodAnywhereRx.IsMatch(s)) return false;
        if (NewExprRx.IsMatch(s)) return false;
        int eq = s.IndexOf('=');
        if (eq >= 0 && eq < openParen) return false;
        return true;
    }
}
'@

function Test-Phase0ConfigAndAssetInvariants {
    $desktopTargets = @(
        @{ Path = 'eng\install\install.ps1'; RequireBinaryTarget = $true },
        @{ Path = 'eng\release\winget\IntoChat.OS.yaml'; RequireBinaryTarget = $true },
        @{ Path = '.github\workflows\ci.yaml'; RequireBinaryTarget = $false }
    )
    foreach ($entry in $desktopTargets) {
        $rel = $entry.Path
        $fullPath = Join-Path $repoRoot $rel
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            Add-Check "Zero Desktop ref ($rel)" $false 'File missing'
            continue
        }
        $content = [System.IO.File]::ReadAllText($fullPath)
        $hasDead = $content -match 'IntoChat\.OS\.Desktop'
        if ($entry.RequireBinaryTarget) {
            $hasTarget = ($content -match 'intochat_os_flutter\.exe') -or ($content -match 'IntoChat\.OS\.Kernel\.exe')
            $passed = (-not $hasDead) -and $hasTarget
            $detail = if ($hasDead) {
                'Contains deleted IntoChat.OS.Desktop reference'
            } elseif (-not $hasTarget) {
                'Missing intochat_os_flutter.exe / IntoChat.OS.Kernel.exe'
            } else {
                'Valid binary targets and zero IntoChat.OS.Desktop'
            }
        } else {
            $passed = -not $hasDead
            $detail = if ($hasDead) { 'Contains deleted IntoChat.OS.Desktop reference' } else { 'Zero IntoChat.OS.Desktop references' }
        }
        Add-Check "Zero Desktop ref ($rel)" $passed $detail
    }

    $secDoc = Join-Path $repoRoot 'ARCHITECTURE-SECURITY.md'
    $secExists = Test-Path -LiteralPath $secDoc -PathType Leaf
    Add-Check 'ARCHITECTURE-SECURITY.md' $secExists $(if ($secExists) { 'Present at repo root' } else { 'Missing at repo root' })

    $lottieDir = Join-Path $repoRoot 'ui\assets\lottie'
    if (Test-Path -LiteralPath $lottieDir -PathType Container) {
        $lottieFiles = @([System.IO.Directory]::EnumerateFiles($lottieDir, '*', [System.IO.SearchOption]::AllDirectories))
        $orbitHits = @($lottieFiles | Where-Object { [System.IO.Path]::GetFileName($_) -ieq 'orbit.lottie' })
        $oversized = @(
            foreach ($lf in $lottieFiles) {
                $ext = [System.IO.Path]::GetExtension($lf)
                if ($ext -ieq '.lottie' -or $ext -ieq '.json') {
                    $fi = [System.IO.FileInfo]::new($lf)
                    if ($fi.Length -gt 51200) { $fi }
                }
            }
        )
        Add-Check 'Lottie orbit.lottie removed' ($orbitHits.Count -eq 0) $(if ($orbitHits.Count -gt 0) { 'orbit.lottie still present' } else { 'Removed' })
        Add-Check 'Lottie <= 50 KB budget' ($oversized.Count -eq 0) $(
            if ($oversized.Count -eq 0) {
                'All .lottie/.json assets <= 51,200 bytes'
            } else {
                "Oversized: $(($oversized | ForEach-Object { "$($_.Name) ($($_.Length) B)" }) -join ', ')"
            }
        )
    } else {
        Add-Check 'Lottie directory' $false 'ui/assets/lottie missing'
    }

    $pubspec = Join-Path $repoRoot 'ui\pubspec.yaml'
    if (Test-Path -LiteralPath $pubspec -PathType Leaf) {
        $hasRive = ([System.IO.File]::ReadAllText($pubspec)) -match '(?m)^\s*rive\s*:'
        Add-Check 'Zero Rive runtime' (-not $hasRive) $(if ($hasRive) { 'rive: dependency found in ui/pubspec.yaml' } else { 'No rive package' })
    } else {
        Add-Check 'ui/pubspec.yaml' $false 'Missing'
    }

    $dependabot = Join-Path $repoRoot '.github\dependabot.yaml'
    if (Test-Path -LiteralPath $dependabot -PathType Leaf) {
        $depText = [System.IO.File]::ReadAllText($dependabot)
        $pubPointsToUi = $depText -match '(?ms)package-ecosystem:\s*pub\s*\r?\n\s*directory:\s*/ui\b'
        $hasLegacyFlutterPath = $depText -match 'IntoChat\.OS\.Modules/Google/Flutter'
        Add-Check 'Dependabot pub -> /ui' ($pubPointsToUi -and (-not $hasLegacyFlutterPath)) $(
            if (-not $pubPointsToUi) { 'pub ecosystem does not point to directory: /ui' }
            elseif ($hasLegacyFlutterPath) { 'Legacy Flutter module path still present' }
            else { 'Points pub ecosystem to /ui' }
        )
    } else {
        Add-Check '.github/dependabot.yaml' $false 'Missing'
    }

    $srcDir = Join-Path $repoRoot 'src'
    if (Test-Path -LiteralPath $srcDir -PathType Container) {
        $vladHits = [System.Collections.Generic.List[string]]::new()
        $stack = [System.Collections.Generic.Stack[string]]::new()
        $stack.Push($srcDir)
        while ($stack.Count -gt 0) {
            $d = $stack.Pop()
            foreach ($sub in [System.IO.Directory]::EnumerateDirectories($d)) {
                $name = [System.IO.Path]::GetFileName($sub)
                if ($name -ine 'bin' -and $name -ine 'obj' -and $name -ine 'artifacts') { $stack.Push($sub) }
            }
            foreach ($f in [System.IO.Directory]::EnumerateFiles($d)) {
                $content = [System.IO.File]::ReadAllText($f)
                if ($content.Contains('/home/vlad', [System.StringComparison]::Ordinal)) {
                    $vladHits.Add($f.Substring($repoRoot.Length + 1))
                }
            }
        }
        Add-Check 'No /home/vlad in src/' ($vladHits.Count -eq 0) $(
            if ($vladHits.Count -eq 0) { 'Zero occurrences' } else { "Found /home/vlad in: $($vladHits -join ', ')" }
        )
    } else {
        Add-Check 'src/ directory' $false 'Missing'
    }
}

function Test-Phase1To6Invariants {
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    if (-not (Test-Path -LiteralPath $propsPath -PathType Leaf)) {
        Add-Check 'Directory.Build.props present' $false 'Missing'
    } else {
        [xml]$propsXml = [System.IO.File]::ReadAllText($propsPath)

        $enforceNodes = @($propsXml.SelectNodes('//EnforceCodeStyleInBuild'))
        $hasUnconditionalTrue = $false
        $conditionalOrFalse = [System.Collections.Generic.List[string]]::new()
        foreach ($node in $enforceNodes) {
            $val = $node.InnerText.Trim()
            $nodeCond = $node.GetAttribute('Condition')
            $parentCond = if ($node.ParentNode -is [System.Xml.XmlElement]) { $node.ParentNode.GetAttribute('Condition') } else { '' }
            if ($val -ieq 'true' -and [string]::IsNullOrWhiteSpace($nodeCond) -and [string]::IsNullOrWhiteSpace($parentCond)) {
                $hasUnconditionalTrue = $true
            } else {
                $conditionalOrFalse.Add("value='$val' cond='$nodeCond$parentCond'")
            }
        }
        $enforceOk = $hasUnconditionalTrue -and ($conditionalOrFalse.Count -eq 0)
        Add-Check 'Directory.Build.props EnforceCodeStyleInBuild=true' $enforceOk $(
            if ($enforceOk) { 'Unconditional <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>' }
            elseif (-not $hasUnconditionalTrue) { "Missing unconditional true ($($conditionalOrFalse -join '; '))" }
            else { "Conditional/false overrides remain: $($conditionalOrFalse -join '; ')" }
        )

        $bannedNodes = @($propsXml.SelectNodes('//AdditionalFiles') | Where-Object { $_.GetAttribute('Include') -match 'BannedTimeSymbols\.txt' })
        Add-Check 'Directory.Build.props wires BannedTimeSymbols.txt' ($bannedNodes.Count -gt 0) $(
            if ($bannedNodes.Count -gt 0) { 'BannedTimeSymbols.txt wired via AdditionalFiles' } else { 'Missing <AdditionalFiles Include="...BannedTimeSymbols.txt" />' }
        )

        $forbiddenSuppressions = [System.Collections.Generic.HashSet[string]]::new(
            [string[]]@('SYSLIB1100', 'SYSLIB1101', 'SYSLIB1104', 'DB0020', 'DB0021', 'DB0023', 'DB0024', 'DB0026', 'DB0029', 'CS0618'),
            [System.StringComparer]::OrdinalIgnoreCase
        )
        $foundForbidden = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
        foreach ($nw in @($propsXml.SelectNodes('//NoWarn | //WarningsNotAsErrors'))) {
            foreach ($tok in ($nw.InnerText -split '[;\s,]+')) {
                $trimmed = $tok.Trim()
                if ($trimmed -and $forbiddenSuppressions.Contains($trimmed)) {
                    [void]$foundForbidden.Add($trimmed)
                }
            }
        }
        Add-Check 'Directory.Build.props no forbidden suppressions' ($foundForbidden.Count -eq 0) $(
            if ($foundForbidden.Count -eq 0) { 'Zero forbidden diagnostic suppressions' } else { "Found suppressed codes: $(($foundForbidden | Sort-Object) -join ', ')" }
        )
    }

    $intochatPath = Join-Path $repoRoot 'intochat.cs'
    if (Test-Path -LiteralPath $intochatPath -PathType Leaf) {
        $icText = [System.IO.File]::ReadAllText($intochatPath)
        $hasVerifyIso = $icText -match '"verify-os-iso"'
        $hasTestMesh = $icText -match '"test-mesh-vms"'
        $verbsOk = $hasVerifyIso -and $hasTestMesh
        Add-Check 'intochat.cs CLI verbs' $verbsOk $(
            if ($verbsOk) { 'Contains verify-os-iso and test-mesh-vms' }
            else { "Missing: $(if (-not $hasVerifyIso) { 'verify-os-iso ' })$(if (-not $hasTestMesh) { 'test-mesh-vms' })" }
        )
    } else {
        Add-Check 'intochat.cs present' $false 'Missing'
    }

    $workflowsDir = Join-Path $repoRoot '.github\workflows'
    $testsDir = Join-Path $repoRoot 'tests'
    if ((Test-Path -LiteralPath $workflowsDir -PathType Container) -and (Test-Path -LiteralPath $testsDir -PathType Container)) {
        $symbolIndex = [GateScanner]::CollectTestSymbols($testsDir)
        $namespaces = $symbolIndex.Namespaces
        $classNames = $symbolIndex.ClassNames

        $filterTargets = [System.Collections.Generic.List[object]]::new()
        $cliFilterRx = [regex]::new('--filter-(class|namespace)\s+["'']?([^"''\s]+)["'']?')
        $matrixFilterRx = [regex]::new('filter_arg\s*:\s*[''"]?--filter-(class|namespace)[''"]?[^\r\n]*?filter_value\s*:\s*[''"]?([^''"\s}]+)[''"]?')
        foreach ($wf in [System.IO.Directory]::EnumerateFiles($workflowsDir, '*.yaml', [System.IO.SearchOption]::TopDirectoryOnly)) {
            $wfName = [System.IO.Path]::GetFileName($wf)
            $wfText = [System.IO.File]::ReadAllText($wf)
            foreach ($m in $cliFilterRx.Matches($wfText)) {
                $val = $m.Groups[2].Value
                if ($val -like '*${{*}}*' -or $val.StartsWith('$')) { continue }
                $filterTargets.Add([pscustomobject]@{ Workflow = $wfName; Kind = $m.Groups[1].Value; Target = $val })
            }
            foreach ($m in $matrixFilterRx.Matches($wfText)) {
                $val = $m.Groups[2].Value
                if ($val -like '*${{*}}*' -or $val.StartsWith('$')) { continue }
                $filterTargets.Add([pscustomobject]@{ Workflow = $wfName; Kind = $m.Groups[1].Value; Target = $val })
            }
        }

        $missingFilters = [System.Collections.Generic.List[string]]::new()
        foreach ($ft in $filterTargets) {
            $pattern = '^' + [regex]::Escape($ft.Target).Replace('\*', '.*').Replace('\?', '.') + '$'
            $rx = [regex]::new($pattern)
            $pool = if ($ft.Kind -eq 'namespace') { $namespaces } else { $classNames }
            $matched = $false
            foreach ($item in $pool) {
                if ($rx.IsMatch($item) -or ($ft.Kind -eq 'namespace' -and -not $ft.Target.Contains('*') -and $item.StartsWith("$($ft.Target).", [System.StringComparison]::Ordinal))) {
                    $matched = $true
                    break
                }
            }
            if (-not $matched) {
                $missingFilters.Add("$($ft.Workflow): --filter-$($ft.Kind) $($ft.Target)")
            }
        }
        Add-Check 'Workflow MTP filter targets exist in tests/' ($missingFilters.Count -eq 0) $(
            if ($missingFilters.Count -eq 0) { "Verified $($filterTargets.Count) filter target(s)" }
            else { "Missing target(s): $($missingFilters -join ', ')" }
        )
    } else {
        Add-Check 'Workflows & tests directories' $false '.github/workflows or tests missing'
    }
}

function Test-StaticHygieneGates {
    param([int]$TargetPhase)

    $blocking = $TargetPhase -ge 6
    $stats = [GateScanner]::ScanHygiene($repoRoot)
    $totalSuppressions = $stats.PragmaWarningDisable + $stats.SuppressMessageAttr + $stats.NullableDisable + $stats.DartIgnoreDirectives

    $cs250Detail = "$($stats.CsFilesOver250) file(s) > 250 LOC; $($stats.CsFilesOver350) file(s) > 350 LOC (scanned $($stats.CsFilesScanned) .cs)"
    if ($stats.SampleOver350Cs.Count -gt 0) {
        $cs250Detail += " [e.g. $($stats.SampleOver350Cs[0..([Math]::Min(2, $stats.SampleOver350Cs.Count - 1))] -join ', ')]"
    }

    $dart350Detail = "$($stats.DartFilesOver350) file(s) > 350 LOC (ui/lib=$($stats.DartLibOver350), ui/test=$($stats.DartTestOver350); scanned $($stats.DartFilesScanned) .dart)"
    if ($stats.SampleOver350Dart.Count -gt 0) {
        $dart350Detail += " [e.g. $($stats.SampleOver350Dart[0..([Math]::Min(2, $stats.SampleOver350Dart.Count - 1))] -join ', ')]"
    }

    $methodDetail = "$($stats.MethodsOver30) method(s)/function(s) > 30 LOC"
    if ($stats.SampleMethods.Count -gt 0) {
        $methodDetail += " [e.g. $($stats.SampleMethods[0..([Math]::Min(2, $stats.SampleMethods.Count - 1))] -join ', ')]"
    }

    $commentDetail = "$($stats.CommentLines) line(s) (CS=$($stats.CsCommentLines), Dart=$($stats.DartCommentLines))"
    $suppDetail = "$totalSuppressions hit(s) (#pragma=$($stats.PragmaWarningDisable), [SuppressMessage]=$($stats.SuppressMessageAttr), #nullable=$($stats.NullableDisable), Dart ignore=$($stats.DartIgnoreDirectives))"

    Add-HygieneMetric -Name 'Hygiene: Hand-written comment lines' -Count $stats.CommentLines -Detail $commentDetail -Blocking $blocking
    Add-HygieneMetric -Name 'Hygiene: C# files > 250 LOC' -Count $stats.CsFilesOver250 -Detail $cs250Detail -Blocking $blocking
    Add-HygieneMetric -Name 'Hygiene: Dart files > 350 LOC (ui/lib, ui/test)' -Count $stats.DartFilesOver350 -Detail $dart350Detail -Blocking $blocking
    Add-HygieneMetric -Name 'Hygiene: Methods/functions > 30 LOC' -Count $stats.MethodsOver30 -Detail $methodDetail -Blocking $blocking
    Add-HygieneMetric -Name 'Hygiene: Suppressions (#pragma/[SuppressMessage]/#nullable/ignore)' -Count $totalSuppressions -Detail $suppDetail -Blocking $blocking
}

function Test-BuildGates {
    param([int]$TargetPhase)

    Push-Location $repoRoot
    try {
        & dotnet build framework/DigitalBrain.slnx -c Release --nologo | Out-Null
        Add-Check 'dotnet build framework/DigitalBrain.slnx' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"

        & dotnet build Intochat.OS.slnx -c Release -p:IntoChatOSNightly=false --nologo | Out-Null
        Add-Check 'dotnet build Intochat.OS.slnx' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"

        if ($TargetPhase -ge 6) {
            & dotnet format Intochat.OS.slnx --verify-no-changes --no-restore | Out-Null
            Add-Check 'dotnet format Intochat.OS.slnx --verify-no-changes' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"
        }
    } finally {
        Pop-Location
    }

    Push-Location (Join-Path $repoRoot 'ui')
    try {
        & dart analyze --fatal-infos | Out-Null
        Add-Check 'dart analyze --fatal-infos' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"
    } finally {
        Pop-Location
    }
}

Write-Host "Running IntoChat OS Phase $Phase gate verification (SkipBuilds=$($SkipBuilds.IsPresent))..." -ForegroundColor Cyan

Test-Phase0ConfigAndAssetInvariants

if ($Phase -ge 1) {
    Test-Phase1To6Invariants
}

Test-StaticHygieneGates -TargetPhase $Phase

if (-not $SkipBuilds) {
    Test-BuildGates -TargetPhase $Phase
}

$sw.Stop()
if ($failures.Count -gt 0) {
    Write-Host "`nGate verification failed ($($failures.Count) issue(s)) in $($sw.ElapsedMilliseconds) ms." -ForegroundColor Red
    exit 1
}

Write-Host "`nAll Phase $Phase gates passed in $($sw.ElapsedMilliseconds) ms." -ForegroundColor Green
exit 0

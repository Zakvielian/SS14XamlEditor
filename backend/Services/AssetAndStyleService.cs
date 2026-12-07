using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SS14XamlEditor.Backend.Models;

namespace SS14XamlEditor.Backend.Services;

public sealed partial class AssetAndStyleService(AppLogService logs) : IDisposable
{
    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".vscode", ".idea", "bin", "obj", "node_modules", "release"
    };

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static readonly Dictionary<string, string> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["White"] = "#FFFFFFFF",
        ["Black"] = "#000000FF",
        ["Transparent"] = "#00000000",
        ["Red"] = "#FF0000FF",
        ["Green"] = "#008000FF",
        ["Lime"] = "#00FF00FF",
        ["Blue"] = "#0000FFFF",
        ["Yellow"] = "#FFFF00FF",
        ["Orange"] = "#FFA500FF",
        ["Cyan"] = "#00FFFFFF",
        ["Aqua"] = "#00FFFFFF",
        ["Magenta"] = "#FF00FFFF",
        ["Purple"] = "#800080FF",
        ["Pink"] = "#FFC0CBFF",
        ["Gray"] = "#808080FF",
        ["Grey"] = "#808080FF",
        ["DarkGray"] = "#A9A9A9FF",
        ["LightGray"] = "#D3D3D3FF",
        ["DarkSlateGray"] = "#2F4F4FFF",
        ["Gold"] = "#FFD700FF",
        ["Silver"] = "#C0C0C0FF",
        ["Brown"] = "#A52A2AFF",
        ["Beige"] = "#F5F5DCFF",
        ["Ivory"] = "#FFFFF0FF",
        ["Wheat"] = "#F5DEB3FF",
        ["Tan"] = "#D2B48CFF",
        ["Crimson"] = "#DC143CFF",
        ["DarkRed"] = "#8B0000FF",
        ["Firebrick"] = "#B22222FF",
        ["CornflowerBlue"] = "#6495EDFF",
        ["SteelBlue"] = "#4682B4FF",
        ["SlateGray"] = "#708090FF",
    };

    private static readonly Dictionary<string, string> KnownStylePropertyConstants = new(StringComparer.Ordinal)
    {
        ["StylePropertyPanel"] = "panel",
        ["StylePropertyStyleBox"] = "stylebox",
        ["StylePropertyBackground"] = "background",
        ["StylePropertyFont"] = "font",
        ["StylePropertyFontColor"] = "font-color",
        ["StylePropertyModulateSelf"] = "modulate-self",
        ["StylePropertyTexture"] = "texture",
        ["StylePropertyPadding"] = "padding",
        ["StylePropertyGrabber"] = "grabber",
        ["StylePropertyFill"] = "fill",
        ["StylePropertyForeground"] = "foreground",
        ["StylePropertyPanelStyleBox"] = "panel",
        ["StylePropertyTabStyleBox"] = "tab-stylebox",
        ["StylePropertyTabStyleBoxInactive"] = "tab-stylebox-inactive",
        ["StylePropertyTabFontColor"] = "tab-font-color",
        ["StylePropertyTabFontColorInactive"] = "tab-font-color-inactive",
        ["StylePseudoClassNormal"] = "normal",
        ["StylePseudoClassHover"] = "hover",
        ["StylePseudoClassPressed"] = "pressed",
        ["StylePseudoClassDisabled"] = "disabled",
        ["StylePseudoClassActive"] = "active",
        ["StylePseudoClassPlaceholder"] = "placeholder",
        ["StyleClassWindowTitle"] = "windowTitle",
        ["StyleClassWindowHeader"] = "windowHeader",
        ["StyleClassWindowHeaderAlert"] = "windowHeaderAlert",
        ["StyleClassWindowPanel"] = "windowPanel",
        ["StyleClassWindowCloseButton"] = "windowCloseButton",
        ["StyleClassWindowHelpButton"] = "windowHelpButton",
        ["StyleClassButton"] = "button",
        ["StyleClassCheckBox"] = "checkBox",
        ["StyleClassCheckBoxChecked"] = "checkBoxChecked",
        ["StyleClassOptionButton"] = "optionButton",
        ["StyleClassOptionTriangle"] = "optionTriangle",
        ["StyleClassOptionsBackground"] = "optionsBackground",
        ["StyleClassListContainerButton"] = "listContainerButton",
        ["StyleClassLineEditNotEditable"] = "notEditable",
        ["StyleClassOutputPanelScrollDownButton"] = "outputPanelScrollDownButton",
        ["StyleClassContextMenuPopup"] = "contextMenuPopup",
        ["StyleClassContextMenuButton"] = "contextMenuButton",
        ["StyleClassExamineButton"] = "examineButton",
        ["StyleClassPlaceholderText"] = "placeholderText",
        ["StyleClassLabelTopButton"] = "topButtonLabel",
        ["StyleClassRedTopButton"] = "redTopButton",
        ["StyleClassMonotoneCheckBox"] = "monotoneCheckBox",
        ["StyleIdentifierTreeButton"] = "treeButton",
        ["StyleClassEvenRow"] = "evenRow",
        ["StyleClassOddRow"] = "oddRow",
        ["StyleClassSelected"] = "selected",
        ["StyleClassLabelHeading"] = "LabelHeading",
        ["StyleClassLabelHeadingBigger"] = "LabelHeadingBigger",
        ["StyleClassLabelSubText"] = "LabelSubText",
        ["StyleClassLabelKeyText"] = "LabelKeyText",
        ["StyleClassLabelSecondaryColor"] = "LabelSecondaryColor",
        ["StyleClassButtonSquare"] = "ButtonSquare",
        ["StyleClassButtonOpenRight"] = "OpenRight",
        ["StyleClassButtonOpenLeft"] = "OpenLeft",
        ["StyleClassButtonOpenBoth"] = "OpenBoth",
        ["StyleClassButtonCaution"] = "Caution",
        ["StyleClassNegative"] = "Negative",
        ["StyleClassPositive"] = "Positive",
        ["StyleClassHighDivider"] = "HighDivider",
        ["StyleClassLowDivider"] = "LowDivider",
        ["StyleClassPanelDark"] = "BackgroundPanel",
        ["StyleClassBackgroundPanel"] = "BackgroundPanel",
        ["StyleClassAngleRect"] = "AngleRect",
        ["StyleClassBorderedWindowPanel"] = "BorderedWindowPanel",
        ["StyleClassWindowFooterText"] = "WindowFooterText",
    };

    private sealed class MutableStyleBox
    {
        public string Kind = "flat";
        public string? BackgroundColor;
        public string? BorderColor;
        public float? BorderTop;
        public float? BorderRight;
        public float? BorderBottom;
        public float? BorderLeft;
        public float? PaddingTop;
        public float? PaddingRight;
        public float? PaddingBottom;
        public float? PaddingLeft;
        public string? TexturePath;
        public string? Modulate;
        public float? PatchTop;
        public float? PatchRight;
        public float? PatchBottom;
        public float? PatchLeft;

        public MutableStyleBox Clone() => new()
        {
            Kind = Kind,
            BackgroundColor = BackgroundColor,
            BorderColor = BorderColor,
            BorderTop = BorderTop,
            BorderRight = BorderRight,
            BorderBottom = BorderBottom,
            BorderLeft = BorderLeft,
            PaddingTop = PaddingTop,
            PaddingRight = PaddingRight,
            PaddingBottom = PaddingBottom,
            PaddingLeft = PaddingLeft,
            TexturePath = TexturePath,
            Modulate = Modulate,
            PatchTop = PatchTop,
            PatchRight = PatchRight,
            PatchBottom = PatchBottom,
            PatchLeft = PatchLeft,
        };

        public StyleBoxDto ToDto() => new(
            Kind: Kind,
            BackgroundColor: BackgroundColor,
            BorderColor: BorderColor,
            BorderTop: BorderTop,
            BorderRight: BorderRight,
            BorderBottom: BorderBottom,
            BorderLeft: BorderLeft,
            PaddingTop: PaddingTop,
            PaddingRight: PaddingRight,
            PaddingBottom: PaddingBottom,
            PaddingLeft: PaddingLeft,
            TexturePath: TexturePath,
            Modulate: Modulate,
            PatchTop: PatchTop,
            PatchRight: PatchRight,
            PatchBottom: PatchBottom,
            PatchLeft: PatchLeft
        );
    }

    private sealed class ParsedFontRef
    {
        public required string Path { get; init; }
        public required int Size { get; init; }
    }

    private sealed class SelectorBuilder
    {
        public string? ElementType;
        public List<string> Classes = [];
        public string? Identifier;
        public string? Pseudo;
        public string? ParentElementType;
        public List<string> ParentClasses = [];
        public bool HasUnresolvedFilter;
    }

    private sealed class StyleFileParseResult
    {
        public required string SourceFile { get; init; }
        public string ThemeName { get; set; } = "Default";
        public List<StyleRuleDto> Rules { get; } = [];
    }

    private sealed class EvalContext
    {
        public Dictionary<string, string> Strings { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Colors { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, float> Numbers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, MutableStyleBox> StyleBoxes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ParsedFontRef> Fonts { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Textures { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> FontFileLookup { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Func<string, string?> NormalizeTexturePath { get; init; } = p => p;
    }

    private sealed class MutableControlHint
    {
        public string? SetSize;
        public string? MinSize;
        public string? SetWidth;
        public string? SetHeight;
        public string? MinWidth;
        public string? MinHeight;
        public string? Text;
        public string? FontColor;
        public string? ModulateSelf;
        public FontSpecDto? Font;

        public ControlHintDto ToDto() => new(
            SetSize, MinSize, SetWidth, SetHeight, MinWidth, MinHeight, Text, FontColor, ModulateSelf, Font);
    }

    private readonly object _lock = new();
    private CancellationTokenSource? _scanCts;
    private volatile string? _rootPath;

    private Task<LocalizationIndexDto> _locTask = Task.FromResult(CreateEmptyLocIndex(false));
    private LocalizationIndexDto _latestLocIndex = CreateEmptyLocIndex(false);
    private Dictionary<string, Dictionary<string, string>> _localesData = new(StringComparer.OrdinalIgnoreCase);

    private Task<StylesCatalogDto> _stylesTask = Task.FromResult(CreateEmptyStyles(false));
    private StylesCatalogDto _latestStyles = CreateEmptyStyles(false);

    [GeneratedRegex(@"^([A-Za-z0-9_-]+)\s*=\s*(.*)$")]
    private static partial Regex FtlKeyRegex();

    [GeneratedRegex(@"^#?([0-9A-Fa-f]{3}|[0-9A-Fa-f]{4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColorRegex();

    public void StartScan(string rootPath)
    {
        lock (_lock)
        {
            _rootPath = rootPath;
            _scanCts?.Cancel();
            _scanCts?.Dispose();
            var cts = new CancellationTokenSource();
            _scanCts = cts;
            var token = cts.Token;

            _latestLocIndex = CreateEmptyLocIndex(true);
            _latestStyles = CreateEmptyStyles(true);

            _locTask = Task.Run(() => RunLocalizationScan(rootPath, token));
            _stylesTask = Task.Run(() => RunStylesScan(rootPath, token));
        }
    }

    public async Task<LocalizationIndexDto> GetLocalizationIndexAsync(bool wait, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task<LocalizationIndexDto> task;
            LocalizationIndexDto snapshot;
            lock (_lock)
            {
                task = _locTask;
                snapshot = _latestLocIndex;
            }

            if (!wait || task.IsCompleted)
                return snapshot;

            var result = await task.WaitAsync(cancellationToken);
            lock (_lock)
            {
                if (_locTask == task)
                    return result;
            }
        }
    }

    public async Task<LocalizationBundleDto> GetLocalizationBundleAsync(string locale, CancellationToken cancellationToken)
    {
        _ = await GetLocalizationIndexAsync(wait: true, cancellationToken);

        Dictionary<string, Dictionary<string, string>> snapshot;
        lock (_lock)
        {
            snapshot = _localesData;
        }

        var merged = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!locale.Equals("en-US", StringComparison.OrdinalIgnoreCase) &&
            snapshot.TryGetValue("en-US", out var enMap))
        {
            foreach (var kv in enMap)
                merged[kv.Key] = kv.Value;
        }

        if (snapshot.TryGetValue(locale, out var locMap))
        {
            foreach (var kv in locMap)
                merged[kv.Key] = kv.Value;
        }

        return new LocalizationBundleDto(locale, merged.Count, merged);
    }

    public async Task<LocalizationBundleDto> ResolveLocalizationKeysAsync(
        string locale,
        IEnumerable<string> keys,
        CancellationToken cancellationToken)
    {
        _ = await GetLocalizationIndexAsync(wait: true, cancellationToken);

        Dictionary<string, Dictionary<string, string>> snapshot;
        lock (_lock)
        {
            snapshot = _localesData;
        }

        snapshot.TryGetValue(locale, out var primaryMap);
        snapshot.TryGetValue("en-US", out var fallbackMap);

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawKey in keys)
        {
            if (string.IsNullOrWhiteSpace(rawKey) || result.ContainsKey(rawKey))
                continue;

            if (primaryMap != null && primaryMap.TryGetValue(rawKey, out var val))
            {
                result[rawKey] = val;
            }
            else if (fallbackMap != null && fallbackMap.TryGetValue(rawKey, out var fb))
            {
                result[rawKey] = fb;
            }
        }

        return new LocalizationBundleDto(locale, result.Count, result);
    }

    public async Task<StylesCatalogDto> GetStylesCatalogAsync(bool wait, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task<StylesCatalogDto> task;
            StylesCatalogDto snapshot;
            lock (_lock)
            {
                task = _stylesTask;
                snapshot = _latestStyles;
            }

            if (!wait || task.IsCompleted)
                return snapshot;

            var result = await task.WaitAsync(cancellationToken);
            lock (_lock)
            {
                if (_stylesTask == task)
                    return result;
            }
        }
    }

    public async Task<CodeBehindHintsDto> AnalyzeCodeBehindHintsAsync(
        string xamlRelativePath,
        CancellationToken cancellationToken)
    {
        var root = _rootPath;
        if (string.IsNullOrWhiteSpace(root))
            return new CodeBehindHintsDto(null, null, new Dictionary<string, ControlHintDto>());

        var styles = await GetStylesCatalogAsync(wait: true, cancellationToken);

        var cleanRel = xamlRelativePath.Trim().Replace('\\', '/').TrimStart('/');
        if (cleanRel.Contains("..") || !cleanRel.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            return new CodeBehindHintsDto(null, null, new Dictionary<string, ControlHintDto>());

        var csRel = cleanRel + ".cs";
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = fullRoot + Path.DirectorySeparatorChar;
        var csFull = Path.GetFullPath(Path.Combine(fullRoot, csRel.Replace('/', Path.DirectorySeparatorChar)));

        if (!csFull.StartsWith(rootWithSep, PathComparison) || !File.Exists(csFull))
            return new CodeBehindHintsDto(null, null, new Dictionary<string, ControlHintDto>());

        var code = await File.ReadAllTextAsync(csFull, Encoding.UTF8, cancellationToken);
        var tree = CSharpSyntaxTree.ParseText(code, cancellationToken: cancellationToken);
        var cu = tree.GetCompilationUnitRoot(cancellationToken);

        var localNumbers = new Dictionary<string, float>(StringComparer.Ordinal);
        var localVectors = new Dictionary<string, (float X, float Y)>(StringComparer.Ordinal);
        var localColors = new Dictionary<string, string>(styles.StaticColors, StringComparer.Ordinal);
        var localStrings = new Dictionary<string, string>(StringComparer.Ordinal);
        var staticFonts = styles.StaticFonts;

        // 1. Собираем локальные константы полей и переменных
        foreach (var v in cu.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (v.Initializer == null) continue;
            var name = v.Identifier.Text;
            var expr = v.Initializer.Value;

            var num = TryEvalFloat(expr, localNumbers);
            if (num.HasValue)
            {
                localNumbers[name] = num.Value;
                continue;
            }

            var vec = TryEvalVector2(expr, localNumbers);
            if (vec.HasValue)
            {
                localVectors[name] = vec.Value;
                continue;
            }

            var col = TryEvalColor(expr, localColors);
            if (col != null)
            {
                localColors[name] = col;
                continue;
            }

            var str = TryEvalSimpleString(expr, localStrings);
            if (str != null)
            {
                localStrings[name] = str;
            }
        }

        FontSpecDto? titleFont = null;
        string? titleText = null;
        var controlHints = new Dictionary<string, MutableControlHint>(StringComparer.Ordinal);

        MutableControlHint GetOrAddHint(string ctrlName)
        {
            if (!controlHints.TryGetValue(ctrlName, out var h))
            {
                h = new MutableControlHint();
                controlHints[ctrlName] = h;
            }
            return h;
        }

        FontSpecDto? ResolveFontExpr(ExpressionSyntax expr)
        {
            var raw = expr.ToString();
            if (expr is InvocationExpressionSyntax inv)
            {
                var exprText = inv.Expression.ToString();
                if (staticFonts.TryGetValue(exprText, out var sf))
                    return sf;

                var shortMethod = GetMethodShortName(inv.Expression);
                if (staticFonts.TryGetValue(shortMethod, out var sfShort))
                    return sfShort;

                if (inv.Expression is MemberAccessExpressionSyntax ma)
                {
                    var qualified = $"{ma.Expression}.{ma.Name.Identifier.Text}";
                    if (staticFonts.TryGetValue(qualified, out var sfQual))
                        return sfQual;
                }
            }
            else if (staticFonts.TryGetValue(raw, out var directFont))
            {
                return directFont;
            }

            return null;
        }

        // Упорядочиваем присваивания так, чтобы конструктор и методы инициализации (например ShowSelectedTime)
        // шли раньше FrameUpdate, чтобы в превью отображалось начальное состояние экрана.
        var orderedAssignments = cu.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .OrderBy(a =>
            {
                var method = a.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
                if (method is ConstructorDeclarationSyntax) return 0;
                var mName = method is MethodDeclarationSyntax md ? md.Identifier.Text : string.Empty;
                if (mName.Contains("FrameUpdate", StringComparison.OrdinalIgnoreCase)) return 2;
                return 1;
            });

        // 2. Анализируем присваивания: Title, TitleFont, SetSize, MinSize, SetWidth/Height, Text, FontColorOverride, ModulateSelfOverride
        foreach (var assign in orderedAssignments)
        {
            if (assign.Left is IdentifierNameSyntax leftId)
            {
                if (leftId.Identifier.Text == "TitleFont")
                {
                    titleFont ??= ResolveFontExpr(assign.Right);
                    continue;
                }
                if (leftId.Identifier.Text == "Title")
                {
                    titleText ??= TryEvalLocOrString(assign.Right, localStrings);
                    continue;
                }
            }

            if (assign.Left is MemberAccessExpressionSyntax ma && ma.Expression is IdentifierNameSyntax ctrlId)
            {
                var ctrlName = ctrlId.Identifier.Text;
                if (ctrlName.StartsWith('_') || !char.IsUpper(ctrlName[0]))
                    continue;

                var propName = ma.Name.Identifier.Text;
                if (propName is "SetSize" or "MinSize")
                {
                    var vec = TryEvalVector2(assign.Right, localNumbers, localVectors);
                    if (vec.HasValue)
                    {
                        var formatted = $"{vec.Value.X.ToString(CultureInfo.InvariantCulture)} {vec.Value.Y.ToString(CultureInfo.InvariantCulture)}";
                        var hint = GetOrAddHint(ctrlName);
                        if (propName == "SetSize" && hint.SetSize == null) hint.SetSize = formatted;
                        if (propName == "MinSize" && hint.MinSize == null) hint.MinSize = formatted;
                    }
                }
                else if (propName is "SetWidth" or "SetHeight" or "MinWidth" or "MinHeight")
                {
                    var num = TryEvalFloat(assign.Right, localNumbers);
                    if (num.HasValue)
                    {
                        var formatted = num.Value.ToString(CultureInfo.InvariantCulture);
                        var hint = GetOrAddHint(ctrlName);
                        if (propName == "SetWidth" && hint.SetWidth == null) hint.SetWidth = formatted;
                        if (propName == "SetHeight" && hint.SetHeight == null) hint.SetHeight = formatted;
                        if (propName == "MinWidth" && hint.MinWidth == null) hint.MinWidth = formatted;
                        if (propName == "MinHeight" && hint.MinHeight == null) hint.MinHeight = formatted;
                    }
                }
                else if (propName == "Text")
                {
                    var hint = GetOrAddHint(ctrlName);
                    if (hint.Text == null)
                    {
                        var locOrStr = TryEvalLocOrString(assign.Right, localStrings);
                        if (!string.IsNullOrWhiteSpace(locOrStr))
                            hint.Text = locOrStr;
                    }
                }
                else if (propName == "FontColorOverride")
                {
                    var hint = GetOrAddHint(ctrlName);
                    if (hint.FontColor == null)
                    {
                        var col = TryEvalColor(assign.Right, localColors);
                        if (col != null) hint.FontColor = col;
                    }
                }
                else if (propName is "ModulateSelfOverride" or "Modulate")
                {
                    var hint = GetOrAddHint(ctrlName);
                    if (hint.ModulateSelf == null)
                    {
                        var col = TryEvalColor(assign.Right, localColors);
                        if (col != null) hint.ModulateSelf = col;
                    }
                }
                else if (propName == "FontOverride")
                {
                    var hint = GetOrAddHint(ctrlName);
                    hint.Font ??= ResolveFontExpr(assign.Right);
                }
            }
        }

        // 3. Analyze font helper invocations across UI controls
        foreach (var inv in cu.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var mName = GetMethodShortName(inv.Expression);
            if (!mName.Contains("Font", StringComparison.OrdinalIgnoreCase))
                continue;

            FontSpecDto? helperFont = null;
            if (inv.Expression is MemberAccessExpressionSyntax ma)
            {
                var owner = ma.Expression.ToString();
                var dot = owner.LastIndexOf('.');
                var shortOwner = dot >= 0 ? owner[(dot + 1)..] : owner;

                staticFonts.TryGetValue($"{shortOwner}.{mName}", out helperFont);
                helperFont ??= staticFonts.TryGetValue($"{shortOwner}.TextFont", out var tf) ? tf : null;
                helperFont ??= staticFonts.TryGetValue($"{shortOwner}.BodyFont", out var bf) ? bf : null;
                helperFont ??= staticFonts.TryGetValue($"{shortOwner}.DefaultFont", out var df) ? df : null;
                helperFont ??= staticFonts.FirstOrDefault(kv =>
                    kv.Key.StartsWith($"{shortOwner}.", StringComparison.Ordinal) &&
                    !kv.Key.Contains("Title", StringComparison.OrdinalIgnoreCase)).Value;
            }
            else
            {
                staticFonts.TryGetValue(mName, out helperFont);
            }

            if (helperFont == null)
                continue;

            foreach (var arg in inv.ArgumentList.Arguments)
            {
                if (arg.Expression is IdentifierNameSyntax id)
                {
                    var name = id.Identifier.Text;
                    if (name.Length > 0 && char.IsUpper(name[0]))
                    {
                        var hint = GetOrAddHint(name);
                        hint.Font ??= helperFont;
                    }
                }
            }
        }

        return new CodeBehindHintsDto(
            TitleFont: titleFont,
            TitleText: titleText,
            Controls: controlHints.ToDictionary(kv => kv.Key, kv => kv.Value.ToDto(), StringComparer.Ordinal)
        );
    }

    public string? ResolveResourceFile(string virtualPath)
    {
        var root = _rootPath;
        if (string.IsNullOrWhiteSpace(root))
            return null;

        var cleaned = virtualPath.Trim().Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Contains(".."))
            return null;

        var resourceRoots = new[]
        {
            Path.Combine(root, "Resources"),
            Path.Combine(root, "RobustToolbox", "Resources")
        };

        var candidateRels = cleaned.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase) ||
                            cleaned.StartsWith("Fonts/", StringComparison.OrdinalIgnoreCase)
            ? new[] { cleaned }
            : new[] { cleaned, $"Textures/{cleaned}" };

        foreach (var resRoot in resourceRoots)
        {
            if (!Directory.Exists(resRoot))
                continue;

            var fullResRoot = Path.GetFullPath(resRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootWithSep = fullResRoot + Path.DirectorySeparatorChar;

            foreach (var rel in candidateRels)
            {
                var combined = Path.GetFullPath(Path.Combine(fullResRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!combined.StartsWith(rootWithSep, PathComparison))
                    continue;

                if (File.Exists(combined))
                    return combined;
            }
        }

        return null;
    }

    public RsiMetaDto? ReadRsiMeta(string rsiVirtualPath, string? requestedState)
    {
        var root = _rootPath;
        if (string.IsNullOrWhiteSpace(root))
            return null;

        var cleaned = rsiVirtualPath.Trim().Replace('\\', '/').TrimStart('/').TrimEnd('/');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Contains(".."))
            return null;

        var resourceRoots = new[]
        {
            Path.Combine(root, "Resources"),
            Path.Combine(root, "RobustToolbox", "Resources")
        };

        var candidateRels = cleaned.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase)
            ? new[] { cleaned }
            : new[] { cleaned, $"Textures/{cleaned}" };

        string? rsiDir = null;
        string? normalizedVirtual = null;

        foreach (var resRoot in resourceRoots)
        {
            if (!Directory.Exists(resRoot))
                continue;

            var fullResRoot = Path.GetFullPath(resRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootWithSep = fullResRoot + Path.DirectorySeparatorChar;

            foreach (var rel in candidateRels)
            {
                var combined = Path.GetFullPath(Path.Combine(fullResRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!combined.StartsWith(rootWithSep, PathComparison))
                    continue;

                if (Directory.Exists(combined) && File.Exists(Path.Combine(combined, "meta.json")))
                {
                    rsiDir = combined;
                    normalizedVirtual = "/" + rel;
                    break;
                }
            }

            if (rsiDir != null)
                break;
        }

        if (rsiDir == null || normalizedVirtual == null)
            return null;

        var metaJson = File.ReadAllText(Path.Combine(rsiDir, "meta.json"), Encoding.UTF8);
        using var doc = JsonDocument.Parse(metaJson);
        var rootEl = doc.RootElement;

        var frameW = 32;
        var frameH = 32;
        if (rootEl.TryGetProperty("size", out var sizeEl))
        {
            if (sizeEl.TryGetProperty("x", out var xEl) && xEl.TryGetInt32(out var w)) frameW = w;
            if (sizeEl.TryGetProperty("y", out var yEl) && yEl.TryGetInt32(out var h)) frameH = h;
        }

        var states = new List<string>();
        if (rootEl.TryGetProperty("states", out var statesEl) && statesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var st in statesEl.EnumerateArray())
            {
                if (st.TryGetProperty("name", out var nameEl))
                {
                    var sName = nameEl.GetString();
                    if (!string.IsNullOrWhiteSpace(sName))
                        states.Add(sName);
                }
            }
        }

        string? chosenState = null;
        if (!string.IsNullOrWhiteSpace(requestedState))
        {
            chosenState = states.FirstOrDefault(s => s.Equals(requestedState, StringComparison.OrdinalIgnoreCase));
        }
        chosenState ??= states.FirstOrDefault();

        string? imageUrl = null;
        if (chosenState != null && File.Exists(Path.Combine(rsiDir, $"{chosenState}.png")))
        {
            var pngVirtual = $"{normalizedVirtual}/{chosenState}.png";
            imageUrl = $"/api/resources/file?path={Uri.EscapeDataString(pngVirtual)}";
        }

        return new RsiMetaDto(normalizedVirtual, chosenState, imageUrl, frameW, frameH, states);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _scanCts?.Cancel();
            _scanCts?.Dispose();
            _scanCts = null;
        }
    }

    // ==================== 1. ЛОКАЛИЗАЦИЯ (.ftl) ====================

    private LocalizationIndexDto RunLocalizationScan(string rootPath, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var localeRoots = new[]
            {
                Path.Combine(rootPath, "RobustToolbox", "Resources", "Locale"),
                Path.Combine(rootPath, "Resources", "Locale")
            };

            var perLocale = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var totalFiles = 0;

            foreach (var localeRoot in localeRoots)
            {
                if (!Directory.Exists(localeRoot))
                    continue;

                foreach (var langDir in Directory.EnumerateDirectories(localeRoot))
                {
                    token.ThrowIfCancellationRequested();
                    var langCode = Path.GetFileName(langDir);
                    if (string.IsNullOrWhiteSpace(langCode))
                        continue;

                    if (!perLocale.TryGetValue(langCode, out var dict))
                    {
                        dict = new Dictionary<string, string>(StringComparer.Ordinal);
                        perLocale[langCode] = dict;
                    }

                    var ftlFiles = Directory.EnumerateFiles(langDir, "*.ftl", SearchOption.AllDirectories).ToList();
                    totalFiles += ftlFiles.Count;

                    var localBag = new ConcurrentBag<List<(string Key, string Value)>>();
                    Parallel.ForEach(
                        ftlFiles,
                        new ParallelOptions { CancellationToken = token },
                        file =>
                        {
                            try
                            {
                                var entries = ParseFtlFile(file);
                                if (entries.Count > 0)
                                    localBag.Add(entries);
                            }
                            catch
                            {
                                // Пропускаем битые .ftl файлы
                            }
                        });

                    foreach (var batch in localBag)
                    {
                        foreach (var (k, v) in batch)
                            dict[k] = v;
                    }
                }
            }

            token.ThrowIfCancellationRequested();

            var orderedLocales = perLocale.Keys
                .OrderBy(k => k.Equals("ru-RU", StringComparison.OrdinalIgnoreCase) ? 0
                            : k.Equals("en-US", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var totalKeys = perLocale.Values.Sum(d => d.Count);
            sw.Stop();

            var indexDto = new LocalizationIndexDto(
                IsReady: true,
                IsScanning: false,
                AvailableLocales: orderedLocales,
                TotalFilesCount: totalFiles,
                TotalKeysCount: totalKeys,
                ElapsedMs: sw.ElapsedMilliseconds,
                Error: null
            );

            lock (_lock)
            {
                if (_rootPath == rootPath)
                {
                    _localesData = perLocale;
                    _latestLocIndex = indexDto;
                }
            }

            logs.Info("Locale", $"Indexed {totalKeys} .ftl entries ({string.Join(", ", orderedLocales)}) from {totalFiles} files in {sw.ElapsedMilliseconds} ms");
            return indexDto;
        }
        catch (OperationCanceledException)
        {
            return CreateEmptyLocIndex(false);
        }
        catch (Exception ex)
        {
            sw.Stop();
            logs.Error("Locale", $"Localization scan failed: {ex.Message}", ex.ToString());
            var failed = new LocalizationIndexDto(false, false, [], 0, 0, sw.ElapsedMilliseconds, ex.Message);
            lock (_lock)
            {
                if (_rootPath == rootPath)
                    _latestLocIndex = failed;
            }
            return failed;
        }
    }

    private static List<(string Key, string Value)> ParseFtlFile(string fullPath)
    {
        var result = new List<(string, string)>();
        var lines = File.ReadAllLines(fullPath, Encoding.UTF8);

        string? currentKey = null;
        var sb = new StringBuilder();
        var skipUntilNextKey = false;

        void Flush()
        {
            if (currentKey != null)
            {
                var val = sb.ToString().Trim();
                if (val.Length > 0)
                    result.Add((currentKey, val));
            }
            currentKey = null;
            sb.Clear();
            skipUntilNextKey = false;
        }

        foreach (var rawLine in lines)
        {
            var trimmedStart = rawLine.TrimStart();
            if (trimmedStart.StartsWith('#'))
                continue;

            var isIndented = rawLine.Length > 0 && (rawLine[0] == ' ' || rawLine[0] == '\t');

            if (!isIndented)
            {
                if (string.IsNullOrWhiteSpace(rawLine))
                {
                    Flush();
                    continue;
                }

                if (rawLine[0] == '-')
                {
                    Flush();
                    skipUntilNextKey = true;
                    continue;
                }

                var m = FtlKeyRegex().Match(rawLine);
                if (m.Success)
                {
                    Flush();
                    currentKey = m.Groups[1].Value;
                    var firstVal = m.Groups[2].Value.Trim();
                    if (firstVal.Length > 0)
                        sb.Append(firstVal);
                }
                else
                {
                    Flush();
                }
            }
            else if (currentKey != null && !skipUntilNextKey)
            {
                if (trimmedStart.StartsWith('.'))
                {
                    Flush();
                    skipUntilNextKey = true;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(trimmedStart))
                {
                    if (sb.Length > 0)
                        sb.Append('\n');
                    sb.Append(trimmedStart.TrimEnd());
                }
            }
        }

        Flush();
        return result;
    }

    // ==================== 2. СТИЛИ (ROSLYN), ШРИФТЫ И КОНСТАНТЫ ====================

    private StylesCatalogDto RunStylesScan(string rootPath, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var fontFiles = DiscoverFontFiles(rootPath, token);
            var csFiles = CollectStyleCandidateFiles(rootPath, token);

            var globalColors = new Dictionary<string, string>(StringComparer.Ordinal);
            var globalStrings = new Dictionary<string, string>(StringComparer.Ordinal);
            var globalTextures = new Dictionary<string, string>(StringComparer.Ordinal);
            var parsedTrees = new List<(string RelativePath, CompilationUnitSyntax Root)>(csFiles.Count);

            foreach (var (fullPath, relPath) in csFiles)
            {
                token.ThrowIfCancellationRequested();
                string text;
                try
                {
                    text = File.ReadAllText(fullPath, Encoding.UTF8);
                }
                catch
                {
                    continue;
                }

                if (!text.Contains("StyleRule", StringComparison.Ordinal) &&
                    !text.Contains("SelectorElement", StringComparison.Ordinal) &&
                    !text.Contains("StyleBoxFlat", StringComparison.Ordinal) &&
                    !text.Contains("StyleBoxTexture", StringComparison.Ordinal) &&
                    !text.Contains("Stylesheet", StringComparison.Ordinal) &&
                    !text.Contains("Sheetlet", StringComparison.Ordinal) &&
                    !text.Contains("Color.FromHex", StringComparison.Ordinal) &&
                    !text.Contains("VectorFont", StringComparison.Ordinal))
                {
                    continue;
                }

                var tree = CSharpSyntaxTree.ParseText(text);
                var cu = tree.GetCompilationUnitRoot(token);
                parsedTrees.Add((relPath, cu));
                CollectGlobalConstants(cu, globalColors, globalStrings, globalTextures);
            }

            token.ThrowIfCancellationRequested();

            var registeredFonts = new Dictionary<string, FontSpecDto>(StringComparer.OrdinalIgnoreCase);
            var fontIndex = 0;

            FontSpecDto RegisterFont(string fontPath, int size)
            {
                var normPath = fontPath.StartsWith('/') ? fontPath : "/" + fontPath;
                if (!registeredFonts.TryGetValue(normPath, out var existing))
                {
                    var fam = $"SS14Font_{fontIndex++}";
                    existing = new FontSpecDto(normPath, size, fam);
                    registeredFonts[normPath] = existing;
                }
                return existing with { Size = size };
            }

            if (fontFiles.TryGetValue("NotoSans-Regular.ttf", out var defaultNoto))
                RegisterFont(defaultNoto, 12);
            else if (fontFiles.Count > 0)
                RegisterFont(fontFiles.Values.First(), 12);

            // Collect static font methods/properties
            var staticFonts = new Dictionary<string, FontSpecDto>(StringComparer.Ordinal);
            foreach (var (_, cu) in parsedTrees)
            {
                CollectStaticFonts(cu, globalStrings, fontFiles, RegisterFont, staticFonts);
            }

            string? NormalizeTexturePath(string raw)
            {
                var clean = raw.Trim().Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(clean))
                    return null;

                if (ResolveResourceFile(clean) != null)
                    return clean.StartsWith('/') ? clean : "/" + clean;

                var withTex = clean.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase)
                    ? "/" + clean
                    : "/Textures/" + clean.TrimStart('/');

                if (ResolveResourceFile(withTex) != null)
                    return withTex;

                return clean.StartsWith('/') ? clean : "/" + clean;
            }

            var themeGroups = new Dictionary<string, List<StyleRuleDto>>(StringComparer.OrdinalIgnoreCase);
            var themeSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Сначала разбираем базовые стили (StyleBase и т.п.), чтобы их StyleBox (BaseButton, BaseAngleRect...)
            // и шрифты унаследовались производными темами (StyleNano, StyleSpace).
            var orderedTrees = parsedTrees
                .OrderBy(t => Path.GetFileNameWithoutExtension(t.RelativePath).Contains("Base", StringComparison.OrdinalIgnoreCase) ? 0
                            : Path.GetFileNameWithoutExtension(t.RelativePath).Contains("Nano", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ToList();

            var sharedBaseStyleBoxes = new Dictionary<string, MutableStyleBox>(StringComparer.Ordinal);
            var sharedBaseTextures = new Dictionary<string, string>(StringComparer.Ordinal);
            var sharedBaseFonts = new Dictionary<string, ParsedFontRef>(StringComparer.Ordinal);

            foreach (var (relPath, cu) in orderedTrees)
            {
                token.ThrowIfCancellationRequested();

                var ctx = new EvalContext
                {
                    FontFileLookup = fontFiles,
                    NormalizeTexturePath = NormalizeTexturePath
                };

                foreach (var kv in KnownStylePropertyConstants) ctx.Strings[kv.Key] = kv.Value;
                foreach (var kv in globalStrings) ctx.Strings[kv.Key] = kv.Value;
                foreach (var kv in globalColors) ctx.Colors[kv.Key] = kv.Value;
                foreach (var kv in globalTextures) ctx.Textures[kv.Key] = kv.Value;
                foreach (var kv in sharedBaseTextures) ctx.Textures[kv.Key] = kv.Value;
                foreach (var kv in staticFonts) ctx.Fonts[kv.Key] = new ParsedFontRef { Path = kv.Value.Path, Size = kv.Value.Size };
                foreach (var kv in sharedBaseFonts) ctx.Fonts[kv.Key] = kv.Value;
                foreach (var kv in sharedBaseStyleBoxes) ctx.StyleBoxes[kv.Key] = kv.Value.Clone();

                var fileResult = ExtractStylesFromCompilationUnit(cu, relPath, ctx, RegisterFont);

                if (Path.GetFileNameWithoutExtension(relPath).Contains("Base", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var kv in ctx.StyleBoxes) sharedBaseStyleBoxes[kv.Key] = kv.Value.Clone();
                    foreach (var kv in ctx.Textures) sharedBaseTextures[kv.Key] = kv.Value;
                    foreach (var kv in ctx.Fonts) sharedBaseFonts[kv.Key] = kv.Value;
                }

                if (fileResult.Rules.Count == 0)
                    continue;

                var themeKey = NormalizeThemeGroupName(fileResult.ThemeName, relPath);
                if (!themeGroups.TryGetValue(themeKey, out var list))
                {
                    list = [];
                    themeGroups[themeKey] = list;
                    themeSources[themeKey] = relPath;
                }
                list.AddRange(fileResult.Rules);
            }

            var themes = new List<StylesheetThemeDto>();

            var genericControlNames = new HashSet<string>(StringComparer.Ordinal)
            {
                "Control", "Container", "BoxContainer", "GridContainer", "PanelContainer",
                "ScrollContainer", "TabContainer", "CenterContainer", "LayoutContainer",
                "SplitContainer", "BaseButton", "ContainerButton", "Button", "TextureButton",
                "CheckBox", "CheckButton", "OptionButton", "Label", "RichTextLabel",
                "LineEdit", "TextEdit", "ProgressBar", "Slider", "ScrollBar", "HScrollBar",
                "VScrollBar", "ItemList", "BaseWindow", "DefaultWindow", "FancyWindow", "Popup"
            };

            var coreWindowClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "windowPanel", "windowHeader", "windowHeaderAlert", "windowTitle",
                "windowCloseButton", "windowHelpButton", "WindowFooterText",
                "BackgroundPanel", "BorderedWindowPanel", "button", "checkBox"
            };

            static bool IsCoreBaseTheme(string key) =>
                key.Contains("Base", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Common", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Robust", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Default", StringComparison.OrdinalIgnoreCase);

            static bool IsNanoTheme(string key) =>
                key.Contains("Nano", StringComparison.OrdinalIgnoreCase);

            var hasNanoOrBase = themeGroups.Keys.Any(k => IsCoreBaseTheme(k) || IsNanoTheme(k));

            var defaultNanoRules = new List<StyleRuleDto>();
            foreach (var kv in themeGroups
                .OrderBy(kv => IsCoreBaseTheme(kv.Key) ? 0 : IsNanoTheme(kv.Key) ? 1 : 2)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (IsCoreBaseTheme(kv.Key) || IsNanoTheme(kv.Key) || !hasNanoOrBase)
                {
                    defaultNanoRules.AddRange(kv.Value);
                }
                else
                {
                    // For secondary/variant stylesheets, keep rules for custom controls/classes so they do not override base DefaultWindow/Button.
                    foreach (var rule in kv.Value)
                    {
                        var isGenericElement = rule.ElementType == null || genericControlNames.Contains(rule.ElementType);
                        var hasOnlyGenericClasses = rule.Classes.Count == 0 || rule.Classes.All(c => coreWindowClasses.Contains(c));
                        if (!isGenericElement || !hasOnlyGenericClasses)
                        {
                            defaultNanoRules.Add(rule);
                        }
                    }
                }
            }

            if (defaultNanoRules.Count > 0)
            {
                themes.Add(new StylesheetThemeDto("Default (SS14 Nano)", null, defaultNanoRules));
            }

            var allOrderedRules = themeGroups
                .OrderBy(kv => IsCoreBaseTheme(kv.Key) ? 0
                             : IsNanoTheme(kv.Key) ? 1
                             : kv.Key.Contains("Space", StringComparison.OrdinalIgnoreCase) ? 2 : 3)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .SelectMany(kv => kv.Value)
                .ToList();

            var namedThemes = themeGroups
                .Where(kv => !kv.Key.Equals("ResCacheExtension", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Value.Count)
                .ToList();

            foreach (var kv in namedThemes)
            {
                themes.Add(new StylesheetThemeDto(kv.Key, themeSources.GetValueOrDefault(kv.Key), kv.Value));
            }

            if (namedThemes.Count > 1 && allOrderedRules.Count > 0 && allOrderedRules.Count != defaultNanoRules.Count)
            {
                themes.Add(new StylesheetThemeDto("All Themes (Merged)", null, allOrderedRules));
            }

            sw.Stop();

            var dto = new StylesCatalogDto(
                IsReady: true,
                IsScanning: false,
                ScannedFilesCount: parsedTrees.Count,
                RulesCount: allOrderedRules.Count,
                ElapsedMs: sw.ElapsedMilliseconds,
                Error: null,
                Fonts: registeredFonts.Values.ToList(),
                Themes: themes,
                StaticColors: globalColors,
                StaticFonts: staticFonts
            );

            lock (_lock)
            {
                if (_rootPath == rootPath)
                {
                    _latestStyles = dto;
                }
            }

            logs.Info("Styles", $"Parsed {allOrderedRules.Count} style rules across {themeGroups.Count} themes, {globalColors.Count} colors, {registeredFonts.Count} fonts in {sw.ElapsedMilliseconds} ms");
            return dto;
        }
        catch (OperationCanceledException)
        {
            return CreateEmptyStyles(false);
        }
        catch (Exception ex)
        {
            sw.Stop();
            logs.Error("Styles", $"Styles scan failed: {ex.Message}", ex.ToString());
            var failed = new StylesCatalogDto(false, false, 0, 0, sw.ElapsedMilliseconds, ex.Message, [], [], new Dictionary<string, string>(), new Dictionary<string, FontSpecDto>());
            lock (_lock)
            {
                if (_rootPath == rootPath)
                    _latestStyles = failed;
            }
            return failed;
        }
    }

    private static Dictionary<string, string> DiscoverFontFiles(string rootPath, CancellationToken token)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var fontRoots = new[]
        {
            (BaseRes: Path.Combine(rootPath, "RobustToolbox", "Resources"), FontsDir: Path.Combine(rootPath, "RobustToolbox", "Resources", "Fonts")),
            (BaseRes: Path.Combine(rootPath, "Resources"), FontsDir: Path.Combine(rootPath, "Resources", "Fonts"))
        };

        foreach (var (baseRes, fontsDir) in fontRoots)
        {
            if (!Directory.Exists(fontsDir))
                continue;

            foreach (var file in Directory.EnumerateFiles(fontsDir, "*.*", SearchOption.AllDirectories))
            {
                token.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".ttf" or ".otf"))
                    continue;

                var rel = "/" + Path.GetRelativePath(baseRes, file).Replace('\\', '/');
                var fileName = Path.GetFileName(file);
                var stem = Path.GetFileNameWithoutExtension(file);
                map[rel] = rel;
                map[fileName] = rel;
                map[stem] = rel;
            }
        }

        return map;
    }

    private static List<(string FullPath, string RelativePath)> CollectStyleCandidateFiles(string rootPath, CancellationToken token)
    {
        var result = new List<(string, string)>();
        var roots = new[]
        {
            Path.Combine(rootPath, "RobustToolbox", "Robust.Client", "UserInterface"),
            Path.Combine(rootPath, "Content.Client", "Stylesheets"),
            Path.Combine(rootPath, "Content.Client")
        };

        var seen = new HashSet<string>(PathComparer);

        foreach (var dir in roots)
        {
            if (!Directory.Exists(dir))
                continue;

            var stack = new Stack<string>();
            stack.Push(dir);

            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var curr = stack.Pop();

                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(curr))
                    {
                        var name = Path.GetFileName(sub);
                        if (!IgnoredDirs.Contains(name))
                            stack.Push(sub);
                    }

                    foreach (var file in Directory.EnumerateFiles(curr, "*.cs"))
                    {
                        var fName = Path.GetFileName(file);
                        var isLikelyStyle =
                            curr.Contains("Style", StringComparison.OrdinalIgnoreCase) ||
                            curr.Contains("Sheetlet", StringComparison.OrdinalIgnoreCase) ||
                            curr.Contains("Theme", StringComparison.OrdinalIgnoreCase) ||
                            fName.Contains("Style", StringComparison.OrdinalIgnoreCase) ||
                            fName.Contains("Sheet", StringComparison.OrdinalIgnoreCase) ||
                            fName.Contains("Palette", StringComparison.OrdinalIgnoreCase) ||
                            fName.Contains("Theme", StringComparison.OrdinalIgnoreCase) ||
                            fName.Contains("Color", StringComparison.OrdinalIgnoreCase) ||
                            fName.Contains("BorderedButton", StringComparison.OrdinalIgnoreCase);

                        if (!isLikelyStyle)
                            continue;

                        if (seen.Add(file))
                        {
                            var rel = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
                            result.Add((file, rel));
                        }
                    }
                }
                catch
                {
                    // Пропускаем недоступные каталоги
                }
            }
        }

        return result;
    }

    private static void CollectGlobalConstants(
        CompilationUnitSyntax root,
        Dictionary<string, string> colors,
        Dictionary<string, string> strings,
        Dictionary<string, string> textures)
    {
        foreach (var field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            var ownerClass = field.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
            foreach (var v in field.Declaration.Variables)
            {
                if (v.Initializer == null) continue;
                var name = v.Identifier.Text;
                var expr = v.Initializer.Value;

                var strVal = TryEvalSimpleString(expr, strings);
                if (strVal != null)
                {
                    strings[name] = strVal;
                    if (ownerClass != null) strings[$"{ownerClass}.{name}"] = strVal;
                    if (strVal.Contains("/Textures/", StringComparison.OrdinalIgnoreCase) ||
                        strVal.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    {
                        textures[name] = strVal;
                        if (ownerClass != null) textures[$"{ownerClass}.{name}"] = strVal;
                    }
                    continue;
                }

                var colVal = TryEvalColor(expr, colors);
                if (colVal != null)
                {
                    colors[name] = colVal;
                    if (ownerClass != null) colors[$"{ownerClass}.{name}"] = colVal;
                }
            }
        }

        foreach (var prop in root.DescendantNodes().OfType<PropertyDeclarationSyntax>())
        {
            var expr = prop.Initializer?.Value ?? prop.ExpressionBody?.Expression;
            if (expr == null) continue;

            var ownerClass = prop.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
            var name = prop.Identifier.Text;

            var colVal = TryEvalColor(expr, colors);
            if (colVal != null)
            {
                colors[name] = colVal;
                if (ownerClass != null) colors[$"{ownerClass}.{name}"] = colVal;
            }
            else
            {
                var strVal = TryEvalSimpleString(expr, strings);
                if (strVal != null)
                {
                    strings[name] = strVal;
                    if (ownerClass != null) strings[$"{ownerClass}.{name}"] = strVal;
                }
            }
        }
    }

    private static void CollectStaticFonts(
        CompilationUnitSyntax root,
        Dictionary<string, string> globalStrings,
        Dictionary<string, string> fontFiles,
        Func<string, int, FontSpecDto> registerFont,
        Dictionary<string, FontSpecDto> staticFonts)
    {
        if (fontFiles.Count == 0) return;

        var tempCtx = new EvalContext { FontFileLookup = fontFiles };
        foreach (var kv in globalStrings) tempCtx.Strings[kv.Key] = kv.Value;

        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var ownerClass = method.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
            if (ownerClass == null) continue;

            var mName = method.Identifier.Text;
            var retType = method.ReturnType.ToString();
            if (!retType.Contains("Font", StringComparison.OrdinalIgnoreCase) &&
                !mName.Contains("Font", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ParsedFontRef? found = null;

            foreach (var oc in method.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                found = TryEvalFont(oc, tempCtx);
                if (found != null) break;
            }

            if (found == null)
            {
                foreach (var subExpr in method.DescendantNodes().OfType<ExpressionSyntax>())
                {
                    var text = TryEvalSimpleString(subExpr, globalStrings);
                    if (text == null) continue;
                    if (text.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                        text.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("/Fonts/", StringComparison.OrdinalIgnoreCase))
                    {
                        var resolved = ResolveFontPath(text, fontFiles);
                        if (resolved != null)
                        {
                            var sizeLit = method.DescendantNodes()
                                .OfType<LiteralExpressionSyntax>()
                                .FirstOrDefault(l => l.IsKind(SyntaxKind.NumericLiteralExpression) &&
                                                     TryEvalFloat(l, null) is >= 6 and <= 72);
                            var size = sizeLit != null ? (int)Math.Round(TryEvalFloat(sizeLit, null) ?? 12) : 14;
                            found = new ParsedFontRef { Path = resolved, Size = size };
                            break;
                        }
                    }
                }
            }

            if (found != null)
            {
                var spec = registerFont(found.Path, found.Size);
                staticFonts[$"{ownerClass}.{mName}"] = spec;
            }
        }
    }

    private static StyleFileParseResult ExtractStylesFromCompilationUnit(
        CompilationUnitSyntax root,
        string relPath,
        EvalContext ctx,
        Func<string, int, FontSpecDto> registerFont)
    {
        var classes = root.DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();
        var primaryClass = classes.FirstOrDefault(c =>
            c.BaseList?.Types.Any(bt =>
            {
                var tName = bt.Type.ToString();
                return tName.Contains("Style", StringComparison.Ordinal) ||
                       tName.Contains("Sheet", StringComparison.Ordinal) ||
                       tName.Contains("Theme", StringComparison.Ordinal);
            }) == true) ?? classes.FirstOrDefault();

        var result = new StyleFileParseResult
        {
            SourceFile = relPath,
            ThemeName = primaryClass?.Identifier.Text ?? Path.GetFileNameWithoutExtension(relPath)
        };

        // 1. Локальные переменные, поля и мутации StyleBox
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case VariableDeclaratorSyntax v when v.Initializer != null:
                    EvaluateAssignmentToSymbol(v.Identifier.Text, v.Initializer.Value, ctx);
                    break;

                case AssignmentExpressionSyntax assign:
                    ProcessAssignmentStatement(assign, ctx);
                    break;

                case InvocationExpressionSyntax inv:
                    ProcessStyleBoxMutationCall(inv, ctx);
                    break;
            }
        }

        // 2. Извлекаем правила StyleRule
        var handledNodes = new HashSet<SyntaxNode>();

        // 2a. new StyleRule(selector, props)
        foreach (var objCreate in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            var typeText = objCreate is ObjectCreationExpressionSyntax oc ? oc.Type.ToString() : string.Empty;
            if (!typeText.EndsWith("StyleRule", StringComparison.Ordinal))
                continue;

            var args = objCreate.ArgumentList?.Arguments;
            if (args == null || args.Value.Count < 2)
                continue;

            var sel = ParseSelectorExpression(args.Value[0].Expression, ctx);
            var rule = BuildRuleFromPropertiesExpr(sel, args.Value[1].Expression, relPath, ctx, registerFont);
            if (rule != null)
            {
                result.Rules.Add(rule);
                handledNodes.Add(objCreate);
            }
        }

        // 2b. Fluent-цепочки Element<T>() / E<T>() / Element(typeof(T)) / Element().Class(...)
        foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (inv.Parent is MemberAccessExpressionSyntax && inv.Parent.Parent is InvocationExpressionSyntax)
                continue;

            if (handledNodes.Contains(inv))
                continue;

            var rule = TryParseFluentStyleRule(inv, relPath, ctx, registerFont);
            if (rule != null)
            {
                result.Rules.Add(rule);
            }
        }

        // 2c. Synthetic rules for custom controls setting StyleBoxOverride / PanelOverride / FontColorOverride in ctor
        if (result.Rules.Count == 0 && primaryClass != null)
        {
            ExtractCustomControlInlineRules(primaryClass, relPath, ctx, registerFont, result.Rules);
        }

        return result;
    }

    private static void ExtractCustomControlInlineRules(
        ClassDeclarationSyntax cls,
        string relPath,
        EvalContext ctx,
        Func<string, int, FontSpecDto> registerFont,
        List<StyleRuleDto> output)
    {
        var className = cls.Identifier.Text;
        MutableStyleBox? box = null;
        string? fontColor = null;
        FontSpecDto? fontSpec = null;

        foreach (var assign in cls.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            var leftName = assign.Left switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
                _ => null
            };

            if (leftName is "StyleBoxOverride" or "PanelOverride" && box == null)
            {
                box = TryEvalStyleBox(assign.Right, ctx);
            }
            else if (leftName == "FontColorOverride" && fontColor == null)
            {
                fontColor = TryEvalColor(assign.Right, ctx.Colors);
            }
            else if (leftName is "FontOverride" or "TitleFont" && fontSpec == null)
            {
                var f = TryEvalFont(assign.Right, ctx);
                if (f != null) fontSpec = registerFont(f.Path, f.Size);
            }
        }

        if (box != null || fontColor != null || fontSpec != null)
        {
            output.Add(new StyleRuleDto(
                ElementType: className,
                Classes: [],
                Pseudo: null,
                ParentElementType: null,
                ParentClasses: [],
                StyleBox: box?.ToDto(),
                FontColor: fontColor,
                ModulateSelf: null,
                Font: fontSpec,
                SourceFile: relPath
            ));
        }
    }

    private static void EvaluateAssignmentToSymbol(string name, ExpressionSyntax expr, EvalContext ctx)
    {
        var strVal = TryEvalSimpleString(expr, ctx.Strings);
        if (strVal != null)
        {
            ctx.Strings[name] = strVal;
            if (strVal.Contains("/Textures/", StringComparison.OrdinalIgnoreCase) ||
                strVal.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Textures[name] = strVal;
            }
            return;
        }

        var numVal = TryEvalFloat(expr, ctx.Numbers);
        if (numVal.HasValue)
        {
            ctx.Numbers[name] = numVal.Value;
            return;
        }

        var colVal = TryEvalColor(expr, ctx.Colors);
        if (colVal != null)
        {
            ctx.Colors[name] = colVal;
            return;
        }

        var texVal = TryEvalTexturePath(expr, ctx);
        if (texVal != null)
        {
            ctx.Textures[name] = texVal;
            return;
        }

        var fontVal = TryEvalFont(expr, ctx);
        if (fontVal != null)
        {
            ctx.Fonts[name] = fontVal;
            return;
        }

        var boxVal = TryEvalStyleBox(expr, ctx);
        if (boxVal != null)
        {
            ctx.StyleBoxes[name] = boxVal;
        }
    }

    private static void ProcessAssignmentStatement(AssignmentExpressionSyntax assign, EvalContext ctx)
    {
        if (assign.Left is MemberAccessExpressionSyntax ma && ma.Expression is IdentifierNameSyntax id)
        {
            if (ctx.StyleBoxes.TryGetValue(id.Identifier.Text, out var box))
            {
                ApplyStyleBoxProperty(box, ma.Name.Identifier.Text, assign.Right, ctx);
                return;
            }
        }

        if (assign.Left is IdentifierNameSyntax leftId)
        {
            EvaluateAssignmentToSymbol(leftId.Identifier.Text, assign.Right, ctx);
        }
    }

    private static void ProcessStyleBoxMutationCall(InvocationExpressionSyntax inv, EvalContext ctx)
    {
        if (inv.Expression is not MemberAccessExpressionSyntax ma)
            return;

        if (ma.Expression is not IdentifierNameSyntax id)
            return;

        if (!ctx.StyleBoxes.TryGetValue(id.Identifier.Text, out var box))
            return;

        var method = ma.Name.Identifier.Text;
        var args = inv.ArgumentList.Arguments;
        if (args.Count < 2)
            return;

        var marginMask = args[0].Expression.ToString();
        var value = TryEvalFloat(args[1].Expression, ctx.Numbers);
        if (!value.HasValue)
            return;

        if (method == "SetPatchMargin")
        {
            ApplyMarginMask(marginMask, value.Value,
                v => box.PatchTop = v, v => box.PatchRight = v,
                v => box.PatchBottom = v, v => box.PatchLeft = v);
        }
        else if (method == "SetContentMarginOverride")
        {
            ApplyMarginMask(marginMask, value.Value,
                v => box.PaddingTop = v, v => box.PaddingRight = v,
                v => box.PaddingBottom = v, v => box.PaddingLeft = v);
        }
    }

    private static StyleRuleDto? TryParseFluentStyleRule(
        InvocationExpressionSyntax outermost,
        string relPath,
        EvalContext ctx,
        Func<string, int, FontSpecDto> registerFont)
    {
        var chain = UnwindFluentChain(outermost);
        if (chain.Count == 0)
            return null;

        var first = chain[0];
        var rootMethod = GetMethodShortName(first.Expression);
        if (rootMethod is not ("Element" or "E" or "Child"))
            return null;

        var sel = new SelectorBuilder();
        MutableStyleBox? styleBox = null;
        string? fontColor = null;
        string? modulateSelf = null;
        FontSpecDto? fontSpec = null;
        string? texturePath = null;
        var hasAnyProp = false;

        foreach (var call in chain)
        {
            var methodName = GetMethodShortName(call.Expression);
            var genericArg = GetFirstGenericArgName(call.Expression);
            var args = call.ArgumentList.Arguments;

            switch (methodName)
            {
                case "Element" or "E":
                    if (genericArg != null)
                    {
                        sel.ElementType = genericArg;
                    }
                    else if (args.Count > 0)
                    {
                        var typeArg = TryEvalTypeOfName(args[0].Expression) ?? TryEvalSimpleString(args[0].Expression, ctx.Strings);
                        if (typeArg != null) sel.ElementType = typeArg;
                    }
                    break;

                case "Class":
                    foreach (var arg in args)
                    {
                        var cls = TryEvalSimpleString(arg.Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(cls))
                            sel.Classes.Add(cls);
                        else
                            sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "Identifier":
                    if (args.Count > 0)
                    {
                        var idVal = TryEvalSimpleString(args[0].Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(idVal))
                            sel.Identifier = idVal;
                        else
                            sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "Pseudo":
                    if (args.Count > 0)
                    {
                        var ps = TryEvalSimpleString(args[0].Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(ps))
                            sel.Pseudo = ps;
                        else
                            sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "Parent":
                    if (args.Count > 0)
                    {
                        var pSel = ParseSelectorExpression(args[0].Expression, ctx);
                        sel.ParentElementType = pSel.ElementType;
                        sel.ParentClasses = pSel.Classes;
                        if (pSel.HasUnresolvedFilter) sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "ParentOf" or "Child":
                    if (sel.ElementType != null || sel.Classes.Count > 0)
                    {
                        sel.ParentElementType = sel.ElementType;
                        sel.ParentClasses = [.. sel.Classes];
                        sel.ElementType = null;
                        sel.Classes = [];
                    }
                    if (genericArg != null)
                    {
                        sel.ElementType = genericArg;
                    }
                    else if (args.Count > 0)
                    {
                        var childSel = ParseSelectorExpression(args[0].Expression, ctx);
                        sel.ElementType = childSel.ElementType ?? sel.ElementType;
                        sel.Classes.AddRange(childSel.Classes);
                        sel.Identifier = childSel.Identifier ?? sel.Identifier;
                        sel.Pseudo = childSel.Pseudo ?? sel.Pseudo;
                        if (childSel.HasUnresolvedFilter) sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "Prop":
                    if (args.Count >= 2)
                    {
                        var propName = TryEvalSimpleString(args[0].Expression, ctx.Strings);
                        if (propName != null)
                        {
                            ApplyRuleProperty(propName, args[1].Expression, ctx, registerFont,
                                ref styleBox, ref fontColor, ref modulateSelf, ref fontSpec, ref texturePath, ref hasAnyProp);
                        }
                    }
                    break;

                case "Box" or "Panel" or "StyleBox" or "PanelOverride":
                    if (args.Count >= 1)
                    {
                        var box = TryEvalStyleBox(args[0].Expression, ctx);
                        if (box != null)
                        {
                            styleBox = box;
                            hasAnyProp = true;
                        }
                    }
                    break;

                case "FontColor":
                    if (args.Count >= 1)
                    {
                        var col = TryEvalColor(args[0].Expression, ctx.Colors);
                        if (col != null)
                        {
                            fontColor = col;
                            hasAnyProp = true;
                        }
                    }
                    break;

                case "Modulate":
                    if (args.Count >= 1)
                    {
                        var col = TryEvalColor(args[0].Expression, ctx.Colors);
                        if (col != null)
                        {
                            modulateSelf = col;
                            hasAnyProp = true;
                        }
                    }
                    break;

                case "Font":
                    if (args.Count >= 1)
                    {
                        var f = TryEvalFont(args[0].Expression, ctx) ?? TryEvalFontFromArgs(call.Expression.ToString(), args, ctx);
                        if (f != null)
                        {
                            fontSpec = registerFont(f.Path, f.Size);
                            hasAnyProp = true;
                        }
                    }
                    break;
            }
        }

        if (!hasAnyProp || sel.HasUnresolvedFilter)
            return null;

        if (sel.ElementType == null && sel.Classes.Count == 0 && sel.Identifier == null)
            return null;

        return new StyleRuleDto(
            ElementType: sel.ElementType,
            Classes: sel.Classes.Distinct(StringComparer.Ordinal).ToList(),
            Pseudo: sel.Pseudo,
            ParentElementType: sel.ParentElementType,
            ParentClasses: sel.ParentClasses,
            StyleBox: styleBox?.ToDto(),
            FontColor: fontColor,
            ModulateSelf: modulateSelf,
            Font: fontSpec,
            SourceFile: relPath,
            Identifier: sel.Identifier,
            TexturePath: texturePath
        );
    }

    private static StyleRuleDto? BuildRuleFromPropertiesExpr(
        SelectorBuilder sel,
        ExpressionSyntax propsExpr,
        string relPath,
        EvalContext ctx,
        Func<string, int, FontSpecDto> registerFont)
    {
        if (sel.HasUnresolvedFilter)
            return null;

        MutableStyleBox? styleBox = null;
        string? fontColor = null;
        string? modulateSelf = null;
        FontSpecDto? fontSpec = null;
        string? texturePath = null;
        var hasAnyProp = false;

        foreach (var creation in propsExpr.DescendantNodesAndSelf().OfType<BaseObjectCreationExpressionSyntax>())
        {
            var args = creation.ArgumentList?.Arguments;
            if (args == null || args.Value.Count < 2)
                continue;

            var propName = TryEvalSimpleString(args.Value[0].Expression, ctx.Strings);
            if (propName == null)
                continue;

            ApplyRuleProperty(propName, args.Value[1].Expression, ctx, registerFont,
                ref styleBox, ref fontColor, ref modulateSelf, ref fontSpec, ref texturePath, ref hasAnyProp);
        }

        if (!hasAnyProp || (sel.ElementType == null && sel.Classes.Count == 0 && sel.Identifier == null))
            return null;

        return new StyleRuleDto(
            ElementType: sel.ElementType,
            Classes: sel.Classes.Distinct(StringComparer.Ordinal).ToList(),
            Pseudo: sel.Pseudo,
            ParentElementType: sel.ParentElementType,
            ParentClasses: sel.ParentClasses,
            StyleBox: styleBox?.ToDto(),
            FontColor: fontColor,
            ModulateSelf: modulateSelf,
            Font: fontSpec,
            SourceFile: relPath,
            Identifier: sel.Identifier,
            TexturePath: texturePath
        );
    }

    private static void ApplyRuleProperty(
        string propName,
        ExpressionSyntax valExpr,
        EvalContext ctx,
        Func<string, int, FontSpecDto> registerFont,
        ref MutableStyleBox? styleBox,
        ref string? fontColor,
        ref string? modulateSelf,
        ref FontSpecDto? fontSpec,
        ref string? texturePath,
        ref bool hasAnyProp)
    {
        switch (propName)
        {
            case "panel" or "stylebox" or "background" or "tab-stylebox" or "foreground":
            {
                var box = TryEvalStyleBox(valExpr, ctx);
                if (box != null)
                {
                    styleBox = box;
                    hasAnyProp = true;
                }
                break;
            }
            case "texture":
            {
                var tex = TryEvalTexturePath(valExpr, ctx);
                if (tex != null)
                {
                    texturePath = tex;
                    hasAnyProp = true;
                }
                break;
            }
            case "font-color" or "tab-font-color":
            {
                var col = TryEvalColor(valExpr, ctx.Colors);
                if (col != null)
                {
                    fontColor = col;
                    hasAnyProp = true;
                }
                break;
            }
            case "modulate-self":
            {
                var col = TryEvalColor(valExpr, ctx.Colors);
                if (col != null)
                {
                    modulateSelf = col;
                    hasAnyProp = true;
                }
                break;
            }
            case "font":
            {
                var f = TryEvalFont(valExpr, ctx);
                if (f != null)
                {
                    fontSpec = registerFont(f.Path, f.Size);
                    hasAnyProp = true;
                }
                break;
            }
        }
    }

    private static SelectorBuilder ParseSelectorExpression(ExpressionSyntax expr, EvalContext ctx)
    {
        var sel = new SelectorBuilder();

        // 1. new SelectorElement(typeof(Button), new[] { "Class" }, null, new[] { "normal" })
        //    или new SelectorChild { Parent = ..., Child = ... }
        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = oc.Type.ToString();
            if (typeName.EndsWith("SelectorElement", StringComparison.Ordinal))
            {
                var args = oc.ArgumentList?.Arguments;
                if (args != null)
                {
                    if (args.Value.Count >= 1)
                        sel.ElementType = TryEvalTypeOfName(args.Value[0].Expression);
                    if (args.Value.Count >= 2 && IsNullLiteral(args.Value[1].Expression) == false)
                    {
                        var classes = TryEvalStringCollection(args.Value[1].Expression, ctx.Strings, out var hadUnresolvedCls);
                        sel.Classes.AddRange(classes);
                        if (hadUnresolvedCls || classes.Count == 0) sel.HasUnresolvedFilter = true;
                    }
                    if (args.Value.Count >= 3 && IsNullLiteral(args.Value[2].Expression) == false)
                    {
                        var idVal = TryEvalSimpleString(args.Value[2].Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(idVal)) sel.Identifier = idVal;
                        else sel.HasUnresolvedFilter = true;
                    }
                    if (args.Value.Count >= 4 && IsNullLiteral(args.Value[3].Expression) == false)
                    {
                        var pseudos = TryEvalStringCollection(args.Value[3].Expression, ctx.Strings, out var hadUnresolvedPs);
                        if (pseudos.Count > 0) sel.Pseudo = pseudos[0];
                        if (hadUnresolvedPs || pseudos.Count == 0) sel.HasUnresolvedFilter = true;
                    }
                }
                return sel;
            }

            if (typeName.EndsWith("SelectorChild", StringComparison.Ordinal))
            {
                ExpressionSyntax? parentExpr = null;
                ExpressionSyntax? childExpr = null;

                if (oc.ArgumentList?.Arguments.Count >= 2)
                {
                    parentExpr = oc.ArgumentList.Arguments[0].Expression;
                    childExpr = oc.ArgumentList.Arguments[1].Expression;
                }

                if (oc.Initializer != null)
                {
                    foreach (var initExpr in oc.Initializer.Expressions)
                    {
                        if (initExpr is AssignmentExpressionSyntax assign && assign.Left is IdentifierNameSyntax id)
                        {
                            if (id.Identifier.Text == "Parent") parentExpr = assign.Right;
                            else if (id.Identifier.Text == "Child") childExpr = assign.Right;
                        }
                    }
                }

                if (childExpr != null)
                    sel = ParseSelectorExpression(childExpr, ctx);

                if (parentExpr != null)
                {
                    var pSel = ParseSelectorExpression(parentExpr, ctx);
                    sel.ParentElementType = pSel.ElementType;
                    sel.ParentClasses = pSel.Classes;
                    if (pSel.HasUnresolvedFilter) sel.HasUnresolvedFilter = true;
                }

                return sel;
            }
        }

        // 2. Fluent-цепочка: Element<Button>().Class(...).Pseudo(...)
        if (expr is InvocationExpressionSyntax inv)
        {
            foreach (var call in UnwindFluentChain(inv))
            {
                var method = GetMethodShortName(call.Expression);
                var genericArg = GetFirstGenericArgName(call.Expression);
                var args = call.ArgumentList.Arguments;

                if (method is "Element" or "E" or "Type")
                {
                    sel.ElementType = genericArg
                        ?? (args.Count > 0 ? (TryEvalTypeOfName(args[0].Expression) ?? TryEvalSimpleString(args[0].Expression, ctx.Strings)) : null);
                }
                else if (method == "Class")
                {
                    foreach (var a in args)
                    {
                        var cls = TryEvalSimpleString(a.Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(cls)) sel.Classes.Add(cls);
                        else sel.HasUnresolvedFilter = true;
                    }
                }
                else if (method is "Identifier" or "Id" && args.Count > 0)
                {
                    var idVal = TryEvalSimpleString(args[0].Expression, ctx.Strings);
                    if (!string.IsNullOrWhiteSpace(idVal)) sel.Identifier = idVal;
                    else sel.HasUnresolvedFilter = true;
                }
                else if (method == "Pseudo" && args.Count > 0)
                {
                    var psVal = TryEvalSimpleString(args[0].Expression, ctx.Strings);
                    if (!string.IsNullOrWhiteSpace(psVal)) sel.Pseudo = psVal;
                    else sel.HasUnresolvedFilter = true;
                }
            }
        }

        return sel;
    }

    private static string? TryEvalTypeOfName(ExpressionSyntax expr)
    {
        if (expr is TypeOfExpressionSyntax typeofExpr)
        {
            var text = typeofExpr.Type.ToString();
            var dot = text.LastIndexOf('.');
            return dot >= 0 ? text[(dot + 1)..] : text;
        }
        return null;
    }

    private static bool IsNullLiteral(ExpressionSyntax expr) =>
        expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NullLiteralExpression);

    private static List<string> TryEvalStringCollection(
        ExpressionSyntax expr,
        Dictionary<string, string> knownStrings,
        out bool hadUnresolved)
    {
        hadUnresolved = false;
        var list = new List<string>();
        if (IsNullLiteral(expr))
            return list;

        var single = TryEvalSimpleString(expr, knownStrings);
        if (single != null)
        {
            list.Add(single);
            return list;
        }

        var sawElements = false;
        foreach (var item in expr.DescendantNodes().OfType<ExpressionSyntax>())
        {
            if (item.Parent is InitializerExpressionSyntax ||
                item.Parent?.GetType().Name == "ExpressionElementSyntax")
            {
                sawElements = true;
                var s = TryEvalSimpleString(item, knownStrings);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s);
                else
                    hadUnresolved = true;
            }
        }

        if (!sawElements)
            hadUnresolved = true;

        return list;
    }

    private static MutableStyleBox? TryEvalStyleBox(ExpressionSyntax expr, EvalContext ctx)
    {
        if (expr is IdentifierNameSyntax id && ctx.StyleBoxes.TryGetValue(id.Identifier.Text, out var existing))
            return existing.Clone();

        if (expr is MemberAccessExpressionSyntax ma && ctx.StyleBoxes.TryGetValue(ma.Name.Identifier.Text, out var memberBox))
            return memberBox.Clone();

        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = oc.Type.ToString();
            if (typeName.EndsWith("StyleBoxFlat", StringComparison.Ordinal))
            {
                var box = new MutableStyleBox { Kind = "flat" };
                if (oc.ArgumentList?.Arguments.Count > 0)
                {
                    var bg = TryEvalColor(oc.ArgumentList.Arguments[0].Expression, ctx.Colors);
                    if (bg != null) box.BackgroundColor = bg;
                }
                ApplyInitializer(box, oc.Initializer, ctx);
                return box;
            }

            if (typeName.EndsWith("StyleBoxTexture", StringComparison.Ordinal))
            {
                MutableStyleBox box;
                if (oc.ArgumentList?.Arguments.Count > 0 &&
                    TryEvalStyleBox(oc.ArgumentList.Arguments[0].Expression, ctx) is { } baseBox)
                {
                    box = baseBox.Clone();
                    box.Kind = "texture";
                }
                else
                {
                    box = new MutableStyleBox { Kind = "texture" };
                }

                ApplyInitializer(box, oc.Initializer, ctx);
                return box;
            }
        }

        if (expr is InvocationExpressionSyntax inv)
        {
            var method = GetMethodShortName(inv.Expression);
            if (method.Contains("PatchStyleBox", StringComparison.OrdinalIgnoreCase) &&
                inv.Expression is MemberAccessExpressionSyntax maPatch)
            {
                var texPath = TryEvalTexturePath(maPatch.Expression, ctx);
                if (texPath != null)
                {
                    var box = new MutableStyleBox { Kind = "texture", TexturePath = texPath };
                    var nums = inv.ArgumentList.Arguments
                        .Select(a => TryEvalFloat(a.Expression, ctx.Numbers))
                        .Where(v => v.HasValue)
                        .Select(v => v!.Value)
                        .ToList();
                    if (nums.Count == 1)
                    {
                        box.PatchLeft = box.PatchTop = box.PatchRight = box.PatchBottom = nums[0];
                    }
                    else if (nums.Count == 2)
                    {
                        box.PatchLeft = box.PatchRight = nums[0];
                        box.PatchTop = box.PatchBottom = nums[1];
                    }
                    else if (nums.Count >= 4)
                    {
                        box.PatchLeft = nums[0];
                        box.PatchTop = nums[1];
                        box.PatchRight = nums[2];
                        box.PatchBottom = nums[3];
                    }
                    return box;
                }
            }

            if (method.Contains("Box", StringComparison.OrdinalIgnoreCase) ||
                method.Contains("Flat", StringComparison.OrdinalIgnoreCase))
            {
                var box = new MutableStyleBox { Kind = "flat" };
                foreach (var arg in inv.ArgumentList.Arguments)
                {
                    var col = TryEvalColor(arg.Expression, ctx.Colors);
                    if (col != null && box.BackgroundColor == null)
                    {
                        box.BackgroundColor = col;
                        continue;
                    }
                    var tex = TryEvalTexturePath(arg.Expression, ctx);
                    if (tex != null)
                    {
                        box.Kind = "texture";
                        box.TexturePath = tex;
                    }
                }
                if (box.BackgroundColor != null || box.TexturePath != null)
                    return box;
            }
        }

        return null;
    }

    private static void ApplyInitializer(MutableStyleBox box, InitializerExpressionSyntax? init, EvalContext ctx)
    {
        if (init == null) return;
        foreach (var expr in init.Expressions)
        {
            if (expr is AssignmentExpressionSyntax assign && assign.Left is IdentifierNameSyntax id)
            {
                ApplyStyleBoxProperty(box, id.Identifier.Text, assign.Right, ctx);
            }
        }
    }

    private static void ApplyStyleBoxProperty(MutableStyleBox box, string propName, ExpressionSyntax valExpr, EvalContext ctx)
    {
        switch (propName)
        {
            case "BackgroundColor":
                box.BackgroundColor = TryEvalColor(valExpr, ctx.Colors) ?? box.BackgroundColor;
                break;

            case "BorderColor":
                box.BorderColor = TryEvalColor(valExpr, ctx.Colors) ?? box.BorderColor;
                break;

            case "Modulate":
                box.Modulate = TryEvalColor(valExpr, ctx.Colors) ?? box.Modulate;
                break;

            case "Texture":
                box.TexturePath = TryEvalTexturePath(valExpr, ctx) ?? box.TexturePath;
                break;

            case "BorderThickness":
            {
                var thick = TryEvalThickness(valExpr, ctx.Numbers);
                if (thick.HasValue)
                {
                    box.BorderLeft = thick.Value.L;
                    box.BorderTop = thick.Value.T;
                    box.BorderRight = thick.Value.R;
                    box.BorderBottom = thick.Value.B;
                }
                break;
            }

            case "ContentMarginTopOverride":
                box.PaddingTop = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PaddingTop;
                break;
            case "ContentMarginRightOverride":
                box.PaddingRight = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PaddingRight;
                break;
            case "ContentMarginBottomOverride":
                box.PaddingBottom = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PaddingBottom;
                break;
            case "ContentMarginLeftOverride":
                box.PaddingLeft = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PaddingLeft;
                break;

            case "PatchMarginTop":
                box.PatchTop = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PatchTop;
                break;
            case "PatchMarginRight":
                box.PatchRight = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PatchRight;
                break;
            case "PatchMarginBottom":
                box.PatchBottom = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PatchBottom;
                break;
            case "PatchMarginLeft":
                box.PatchLeft = TryEvalFloat(valExpr, ctx.Numbers) ?? box.PatchLeft;
                break;
        }
    }

    private static string? TryEvalTexturePath(ExpressionSyntax expr, EvalContext ctx)
    {
        if (expr is IdentifierNameSyntax id && ctx.Textures.TryGetValue(id.Identifier.Text, out var t))
            return ctx.NormalizeTexturePath(t);

        if (expr is MemberAccessExpressionSyntax ma)
        {
            if (ctx.Textures.TryGetValue(ma.ToString(), out var tFull))
                return ctx.NormalizeTexturePath(tFull);
            if (ctx.Textures.TryGetValue(ma.Name.Identifier.Text, out var tShort))
                return ctx.NormalizeTexturePath(tShort);
        }

        if (expr is InvocationExpressionSyntax inv)
        {
            var m = GetMethodShortName(inv.Expression);
            if (m is "GetTexture" or "GetResource" or "GetTextureOrNull" or "Sprite" &&
                inv.ArgumentList.Arguments.Count > 0)
            {
                var argExpr = inv.ArgumentList.Arguments[0].Expression;
                var path = TryEvalSimpleString(argExpr, ctx.Strings) ?? TryEvalTexturePath(argExpr, ctx);
                if (path != null)
                    return ctx.NormalizeTexturePath(path);
            }
        }

        if (expr is BaseObjectCreationExpressionSyntax oc && oc.ArgumentList?.Arguments.Count > 0)
        {
            var path = TryEvalSimpleString(oc.ArgumentList.Arguments[0].Expression, ctx.Strings);
            if (path != null && (path.Contains('/') || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
                return ctx.NormalizeTexturePath(path);
        }

        var directStr = TryEvalSimpleString(expr, ctx.Strings);
        if (directStr != null && (directStr.Contains('/') || directStr.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            return ctx.NormalizeTexturePath(directStr);

        return null;
    }

    private static ParsedFontRef? TryEvalFont(ExpressionSyntax expr, EvalContext ctx)
    {
        if (expr is IdentifierNameSyntax id && ctx.Fonts.TryGetValue(id.Identifier.Text, out var existing))
            return existing;

        if (expr is MemberAccessExpressionSyntax ma && ctx.Fonts.TryGetValue(ma.ToString(), out var memberFont))
            return memberFont;

        if (expr is InvocationExpressionSyntax inv)
        {
            var exprFull = inv.Expression.ToString();
            if (ctx.Fonts.TryGetValue(exprFull, out var staticFontMatch))
                return staticFontMatch;

            var method = GetMethodShortName(inv.Expression);
            if (method.Contains("Font", StringComparison.OrdinalIgnoreCase) ||
                method.Contains("Noto", StringComparison.OrdinalIgnoreCase) ||
                exprFull.Contains("Font", StringComparison.OrdinalIgnoreCase) ||
                exprFull.Contains("Noto", StringComparison.OrdinalIgnoreCase))
            {
                var fromArgs = TryEvalFontFromArgs(exprFull, inv.ArgumentList.Arguments, ctx);
                if (fromArgs != null)
                    return fromArgs;
            }
        }

        if (expr is ObjectCreationExpressionSyntax objCreate &&
            objCreate.Type.ToString().Contains("Font", StringComparison.OrdinalIgnoreCase) &&
            objCreate.ArgumentList != null)
        {
            string? fontHint = null;
            var size = 12;
            foreach (var arg in objCreate.ArgumentList.Arguments)
            {
                var n = TryEvalFloat(arg.Expression, ctx.Numbers);
                if (n.HasValue && n.Value >= 6 && n.Value <= 72)
                {
                    size = (int)Math.Round(n.Value);
                    continue;
                }
                var strArg = TryEvalSimpleString(arg.Expression, ctx.Strings);
                if (strArg != null)
                {
                    fontHint = strArg;
                    continue;
                }
                foreach (var subExpr in arg.Expression.DescendantNodes().OfType<ExpressionSyntax>())
                {
                    var s = TryEvalSimpleString(subExpr, ctx.Strings);
                    if (s != null && (s.Contains("/Fonts/", StringComparison.OrdinalIgnoreCase) ||
                                      s.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                                      s.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)))
                    {
                        fontHint = s;
                        break;
                    }
                }
            }

            var resolvedPath = ResolveFontPath(fontHint ?? "NotoSans-Regular", ctx.FontFileLookup);
            if (resolvedPath != null)
                return new ParsedFontRef { Path = resolvedPath, Size = size };
        }

        return null;
    }

    private static ParsedFontRef? TryEvalFontFromArgs(
        string exprHint,
        SeparatedSyntaxList<ArgumentSyntax> args,
        EvalContext ctx)
    {
        string? fontHint = null;
        string? styleHint = null;
        var isDisplay = exprHint.Contains("Display", StringComparison.OrdinalIgnoreCase);
        int? size = null;

        foreach (var arg in args)
        {
            var argName = arg.NameColon?.Name.Identifier.Text;
            var rawArg = arg.Expression.ToString();

            if (string.Equals(argName, "display", StringComparison.OrdinalIgnoreCase) &&
                rawArg.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                isDisplay = true;
                continue;
            }

            var s = TryEvalSimpleString(arg.Expression, ctx.Strings);
            if (s != null)
            {
                fontHint = s;
                continue;
            }

            var n = TryEvalFloat(arg.Expression, ctx.Numbers);
            if (n.HasValue && n.Value >= 6 && n.Value <= 72)
            {
                size = (int)Math.Round(n.Value);
                continue;
            }

            // Fallback: resCache.GetFont(new[] { "/Fonts/NotoSans/NotoSans-Bold.ttf", ... }, 16)
            if (fontHint == null)
            {
                var firstFontStr = arg.Expression.DescendantNodes()
                    .OfType<ExpressionSyntax>()
                    .Select(e => TryEvalSimpleString(e, ctx.Strings))
                    .FirstOrDefault(v => v != null && (v.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                                                       v.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)));
                if (firstFontStr != null)
                {
                    fontHint = firstFontStr;
                    continue;
                }
            }

            if (rawArg.Contains("BoldItalic", StringComparison.OrdinalIgnoreCase))
                styleHint = "BoldItalic";
            else if (rawArg.Contains("Bold", StringComparison.OrdinalIgnoreCase))
                styleHint = "Bold";
            else if (rawArg.Contains("Italic", StringComparison.OrdinalIgnoreCase))
                styleHint = "Italic";
            else if (rawArg.Contains("Mono", StringComparison.OrdinalIgnoreCase))
                styleHint = "Mono";
        }

        if (fontHint == null && size == null && styleHint == null)
            return null;

        var combinedHint = fontHint ?? (styleHint != null ? $"{exprHint} {styleHint}" : exprHint);
        if (isDisplay && !combinedHint.Contains("Display", StringComparison.OrdinalIgnoreCase))
            combinedHint = $"Display {combinedHint}";

        var resolvedPath = ResolveFontPath(combinedHint, ctx.FontFileLookup);
        if (resolvedPath == null)
            return null;

        return new ParsedFontRef { Path = resolvedPath, Size = size ?? 12 };
    }

    private static string? ResolveFontPath(string hint, Dictionary<string, string> lookup)
    {
        if (lookup.Count == 0)
            return null;

        var clean = hint.Trim().Replace('\\', '/');
        if (lookup.TryGetValue(clean, out var exact))
            return exact;

        if (clean.StartsWith('/'))
        {
            if (lookup.TryGetValue(clean, out var exactSlash))
                return exactSlash;
        }
        else if (lookup.TryGetValue("/" + clean, out var withSlash))
        {
            return withSlash;
        }

        var fileName = Path.GetFileName(clean);
        if (!string.IsNullOrEmpty(fileName) && lookup.TryGetValue(fileName, out var byFile))
            return byFile;

        var wantDisplay = clean.Contains("Display", StringComparison.OrdinalIgnoreCase);

        if (clean.Contains("BoldItalic", StringComparison.OrdinalIgnoreCase))
        {
            if (wantDisplay && lookup.TryGetValue("NotoSansDisplay-BoldItalic.ttf", out var dbi)) return dbi;
            if (lookup.TryGetValue("NotoSans-BoldItalic.ttf", out var bi)) return bi;
        }

        if (clean.Contains("Bold", StringComparison.OrdinalIgnoreCase))
        {
            if (wantDisplay && lookup.TryGetValue("NotoSansDisplay-Bold.ttf", out var db)) return db;
            if (lookup.TryGetValue("NotoSans-Bold.ttf", out var b)) return b;
        }

        if (clean.Contains("Italic", StringComparison.OrdinalIgnoreCase))
        {
            if (wantDisplay && lookup.TryGetValue("NotoSansDisplay-Italic.ttf", out var di)) return di;
            if (lookup.TryGetValue("NotoSans-Italic.ttf", out var it)) return it;
        }

        if (wantDisplay && lookup.TryGetValue("NotoSansDisplay-Regular.ttf", out var dr))
            return dr;

        if (clean.Contains("Mono", StringComparison.OrdinalIgnoreCase))
        {
            var mono = lookup.FirstOrDefault(kv => kv.Key.Contains("Mono", StringComparison.OrdinalIgnoreCase)).Value;
            if (mono != null) return mono;
        }

        if (lookup.TryGetValue("NotoSans-Regular.ttf", out var reg))
            return reg;

        return lookup.Values.FirstOrDefault();
    }

    private static string? TryEvalColor(ExpressionSyntax expr, Dictionary<string, string> knownColors)
    {
        if (expr is IdentifierNameSyntax id)
        {
            if (knownColors.TryGetValue(id.Identifier.Text, out var c)) return c;
            if (NamedColors.TryGetValue(id.Identifier.Text, out var nc)) return nc;
            return null;
        }

        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = ma.ToString();
            if (knownColors.TryGetValue(full, out var cFull)) return cFull;
            if (knownColors.TryGetValue(ma.Name.Identifier.Text, out var cShort)) return cShort;

            if (ma.Expression.ToString().EndsWith("Color", StringComparison.Ordinal) &&
                NamedColors.TryGetValue(ma.Name.Identifier.Text, out var named))
            {
                return named;
            }
            return null;
        }

        if (expr is InvocationExpressionSyntax inv)
        {
            var m = GetMethodShortName(inv.Expression);
            var args = inv.ArgumentList.Arguments;

            if (m == "FromHex" && args.Count >= 1 &&
                args[0].Expression is LiteralExpressionSyntax hexLit &&
                hexLit.IsKind(SyntaxKind.StringLiteralExpression))
            {
                return NormalizeHexColor(hexLit.Token.ValueText);
            }

            if (m == "WithAlpha" && inv.Expression is MemberAccessExpressionSyntax maInner && args.Count >= 1)
            {
                var baseCol = TryEvalColor(maInner.Expression, knownColors);
                var alpha = TryEvalFloat(args[0].Expression, null);
                if (baseCol != null && alpha.HasValue)
                    return ApplyAlphaToHex(baseCol, alpha.Value);
            }

            if (m is "FromSrgb" or "FromHsv" && args.Count >= 1)
            {
                var inner = TryEvalColor(args[0].Expression, knownColors);
                if (inner != null) return inner;
            }
        }

        if (expr is BaseObjectCreationExpressionSyntax oc && oc.ArgumentList != null)
        {
            var isColor = oc is ImplicitObjectCreationExpressionSyntax ||
                          (oc is ObjectCreationExpressionSyntax o && o.Type.ToString().EndsWith("Color", StringComparison.Ordinal));
            if (isColor && oc.ArgumentList.Arguments.Count is 3 or 4)
            {
                var vals = oc.ArgumentList.Arguments
                    .Select(a => TryEvalFloat(a.Expression, null))
                    .ToArray();

                if (vals.All(v => v.HasValue))
                {
                    var isByteRange = vals.Any(v => v!.Value > 1.01f);
                    byte ToByte(float v) => isByteRange
                        ? (byte)Math.Clamp((int)Math.Round(v), 0, 255)
                        : (byte)Math.Clamp((int)Math.Round(v * 255f), 0, 255);

                    var r = ToByte(vals[0]!.Value);
                    var g = ToByte(vals[1]!.Value);
                    var b = ToByte(vals[2]!.Value);
                    var a = vals.Length == 4 ? ToByte(vals[3]!.Value) : (byte)255;
                    return $"#{r:X2}{g:X2}{b:X2}{a:X2}";
                }
            }
        }

        return null;
    }

    private static string? NormalizeHexColor(string raw)
    {
        var m = HexColorRegex().Match(raw.Trim());
        if (!m.Success) return null;
        var hex = m.Groups[1].Value.ToUpperInvariant();
        return hex.Length switch
        {
            3 => $"#{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}FF",
            4 => $"#{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}{hex[3]}{hex[3]}",
            6 => $"#{hex}FF",
            8 => $"#{hex}",
            _ => null
        };
    }

    private static string ApplyAlphaToHex(string hexColor, float alpha)
    {
        var norm = NormalizeHexColor(hexColor);
        if (norm == null) return hexColor;
        var aByte = alpha > 1.01f
            ? (byte)Math.Clamp((int)Math.Round(alpha), 0, 255)
            : (byte)Math.Clamp((int)Math.Round(alpha * 255f), 0, 255);
        return $"{norm[..7]}{aByte:X2}";
    }

    private static string? TryEvalSimpleString(ExpressionSyntax expr, Dictionary<string, string> knownStrings)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
            return lit.Token.ValueText;

        if (expr is IdentifierNameSyntax id && knownStrings.TryGetValue(id.Identifier.Text, out var val))
            return val;

        if (expr is MemberAccessExpressionSyntax ma)
        {
            var full = ma.ToString();
            if (knownStrings.TryGetValue(full, out var fullVal)) return fullVal;
            if (knownStrings.TryGetValue(ma.Name.Identifier.Text, out var shortVal)) return shortVal;
        }

        if (expr is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.AddExpression))
        {
            var l = TryEvalSimpleString(bin.Left, knownStrings);
            var r = TryEvalSimpleString(bin.Right, knownStrings);
            if (l != null && r != null) return l + r;
        }

        return null;
    }

    private static string? TryEvalLocOrString(ExpressionSyntax expr, Dictionary<string, string> knownStrings)
    {
        if (expr is InvocationExpressionSyntax inv &&
            GetMethodShortName(inv.Expression) == "GetString" &&
            inv.ArgumentList.Arguments.Count >= 1)
        {
            var arg0 = inv.ArgumentList.Arguments[0].Expression;
            if (arg0 is ConditionalExpressionSyntax cond)
            {
                var k1 = TryEvalSimpleString(cond.WhenTrue, knownStrings);
                if (k1 != null) return $"{{Loc '{k1}'}}";
            }

            var key = TryEvalSimpleString(arg0, knownStrings);
            if (key != null) return $"{{Loc '{key}'}}";
        }

        return TryEvalSimpleString(expr, knownStrings);
    }

    private static float? TryEvalFloat(ExpressionSyntax expr, Dictionary<string, float>? knownNums)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression))
        {
            var raw = lit.Token.ValueText.TrimEnd('f', 'F', 'd', 'D', 'm', 'M');
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                return f;
        }

        if (expr is PrefixUnaryExpressionSyntax prefix && prefix.IsKind(SyntaxKind.UnaryMinusExpression))
        {
            var inner = TryEvalFloat(prefix.Operand, knownNums);
            return inner.HasValue ? -inner.Value : null;
        }

        if (expr is IdentifierNameSyntax id && knownNums != null && knownNums.TryGetValue(id.Identifier.Text, out var n))
            return n;

        return null;
    }

    private static (float X, float Y)? TryEvalVector2(
        ExpressionSyntax expr,
        Dictionary<string, float> knownNums,
        Dictionary<string, (float X, float Y)>? knownVecs = null)
    {
        if (expr is IdentifierNameSyntax id && knownVecs != null && knownVecs.TryGetValue(id.Identifier.Text, out var v))
            return v;

        if (expr is BaseObjectCreationExpressionSyntax oc && oc.ArgumentList?.Arguments.Count == 2)
        {
            var x = TryEvalFloat(oc.ArgumentList.Arguments[0].Expression, knownNums);
            var y = TryEvalFloat(oc.ArgumentList.Arguments[1].Expression, knownNums);
            if (x.HasValue && y.HasValue)
                return (x.Value, y.Value);
        }

        return null;
    }

    private static (float L, float T, float R, float B)? TryEvalThickness(
        ExpressionSyntax expr,
        Dictionary<string, float> knownNums)
    {
        if (expr is BaseObjectCreationExpressionSyntax oc && oc.ArgumentList != null)
        {
            var nums = oc.ArgumentList.Arguments
                .Select(a => TryEvalFloat(a.Expression, knownNums))
                .ToArray();

            if (nums.All(n => n.HasValue))
            {
                if (nums.Length == 1)
                {
                    var a = nums[0]!.Value;
                    return (a, a, a, a);
                }
                if (nums.Length == 2)
                {
                    var h = nums[0]!.Value;
                    var v = nums[1]!.Value;
                    return (h, v, h, v);
                }
                if (nums.Length == 4)
                {
                    return (nums[0]!.Value, nums[1]!.Value, nums[2]!.Value, nums[3]!.Value);
                }
            }
        }
        return null;
    }

    private static void ApplyMarginMask(
        string maskExpr,
        float value,
        Action<float> setTop,
        Action<float> setRight,
        Action<float> setBottom,
        Action<float> setLeft)
    {
        var any = false;
        if (maskExpr.Contains("All", StringComparison.OrdinalIgnoreCase))
        {
            setTop(value); setRight(value); setBottom(value); setLeft(value);
            return;
        }
        if (maskExpr.Contains("Horizontal", StringComparison.OrdinalIgnoreCase))
        {
            setLeft(value); setRight(value);
            any = true;
        }
        if (maskExpr.Contains("Vertical", StringComparison.OrdinalIgnoreCase))
        {
            setTop(value); setBottom(value);
            any = true;
        }
        if (maskExpr.Contains("Top", StringComparison.OrdinalIgnoreCase)) { setTop(value); any = true; }
        if (maskExpr.Contains("Right", StringComparison.OrdinalIgnoreCase)) { setRight(value); any = true; }
        if (maskExpr.Contains("Bottom", StringComparison.OrdinalIgnoreCase)) { setBottom(value); any = true; }
        if (maskExpr.Contains("Left", StringComparison.OrdinalIgnoreCase)) { setLeft(value); any = true; }

        if (!any)
        {
            setTop(value); setRight(value); setBottom(value); setLeft(value);
        }
    }

    private static List<InvocationExpressionSyntax> UnwindFluentChain(InvocationExpressionSyntax outermost)
    {
        var list = new List<InvocationExpressionSyntax>();
        ExpressionSyntax? curr = outermost;
        while (curr is InvocationExpressionSyntax inv)
        {
            list.Add(inv);
            if (inv.Expression is MemberAccessExpressionSyntax ma)
                curr = ma.Expression;
            else
                break;
        }
        list.Reverse();
        return list;
    }

    private static string GetMethodShortName(ExpressionSyntax expr) => expr switch
    {
        MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
        GenericNameSyntax g => g.Identifier.Text,
        IdentifierNameSyntax id => id.Identifier.Text,
        _ => string.Empty
    };

    private static string? GetFirstGenericArgName(ExpressionSyntax expr)
    {
        var g = expr switch
        {
            MemberAccessExpressionSyntax ma when ma.Name is GenericNameSyntax mg => mg,
            GenericNameSyntax direct => direct,
            _ => null
        };

        var first = g?.TypeArgumentList.Arguments.FirstOrDefault();
        if (first == null) return null;
        var text = first.ToString();
        var dot = text.LastIndexOf('.');
        return dot >= 0 ? text[(dot + 1)..] : text;
    }

    private static string NormalizeThemeGroupName(string className, string relPath)
    {
        var normalized = relPath.Replace('\\', '/');
        var sheetletIdx = normalized.IndexOf("Sheetlets/", StringComparison.OrdinalIgnoreCase);
        if (sheetletIdx >= 0)
        {
            var rest = normalized[(sheetletIdx + "Sheetlets/".Length)..];
            var slash = rest.IndexOf('/');
            if (slash > 0)
                return $"Sheetlets: {rest[..slash]}";
        }

        return className;
    }

    private static LocalizationIndexDto CreateEmptyLocIndex(bool isScanning) =>
        new(false, isScanning, [], 0, 0, 0, null);

    private static StylesCatalogDto CreateEmptyStyles(bool isScanning) =>
        new(false, isScanning, 0, 0, 0, null, [], [], new Dictionary<string, string>(), new Dictionary<string, FontSpecDto>());
}

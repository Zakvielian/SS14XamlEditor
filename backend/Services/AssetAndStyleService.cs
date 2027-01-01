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
        ["SlateGrey"] = "#708090FF",
        ["DarkSlateGrey"] = "#2F4F4FFF",
        ["LightSlateGray"] = "#778899FF",
        ["LightSlateGrey"] = "#778899FF",
        ["DimGray"] = "#696969FF",
        ["DimGrey"] = "#696969FF",
        ["DarkGrey"] = "#A9A9A9FF",
        ["LightGrey"] = "#D3D3D3FF",
        ["Gainsboro"] = "#DCDCDCFF",
        ["WhiteSmoke"] = "#F5F5F5FF",
        ["Snow"] = "#FFFAFAFF",
        ["AliceBlue"] = "#F0F8FFFF",
        ["Azure"] = "#F0FFFFFF",
        ["GhostWhite"] = "#F8F8FFFF",
        ["FloralWhite"] = "#FFFAF0FF",
        ["Honeydew"] = "#F0FFF0FF",
        ["MintCream"] = "#F5FFFAFF",
        ["Navy"] = "#000080FF",
        ["DarkBlue"] = "#00008BFF",
        ["MediumBlue"] = "#0000CDFF",
        ["RoyalBlue"] = "#4169E1FF",
        ["MidnightBlue"] = "#191970FF",
        ["DodgerBlue"] = "#1E90FFFF",
        ["DeepSkyBlue"] = "#00BFFFFF",
        ["SkyBlue"] = "#87CEEBFF",
        ["LightBlue"] = "#ADD8E6FF",
        ["PowderBlue"] = "#B0E0E6FF",
        ["CadetBlue"] = "#5F9EA0FF",
        ["LightSteelBlue"] = "#B0C4DEFF",
        ["SlateBlue"] = "#6A5ACDFF",
        ["DarkSlateBlue"] = "#483D8BFF",
        ["BlueViolet"] = "#8A2BE2FF",
        ["Indigo"] = "#4B0082FF",
        ["DarkViolet"] = "#9400D3FF",
        ["DarkMagenta"] = "#8B008BFF",
        ["MediumPurple"] = "#9370DBFF",
        ["Violet"] = "#EE82EEFF",
        ["Plum"] = "#DDA0DDFF",
        ["Orchid"] = "#DA70D6FF",
        ["Lavender"] = "#E6E6FAFF",
        ["DeepPink"] = "#FF1493FF",
        ["HotPink"] = "#FF69B4FF",
        ["IndianRed"] = "#CD5C5CFF",
        ["LightCoral"] = "#F08080FF",
        ["Salmon"] = "#FA8072FF",
        ["Coral"] = "#FF7F50FF",
        ["Tomato"] = "#FF6347FF",
        ["OrangeRed"] = "#FF4500FF",
        ["DarkOrange"] = "#FF8C00FF",
        ["Maroon"] = "#800000FF",
        ["DarkGreen"] = "#006400FF",
        ["ForestGreen"] = "#228B22FF",
        ["SeaGreen"] = "#2E8B57FF",
        ["MediumSeaGreen"] = "#3CB371FF",
        ["PaleGreen"] = "#98FB98FF",
        ["LightGreen"] = "#90EE90FF",
        ["SpringGreen"] = "#00FF7FFF",
        ["Chartreuse"] = "#7FFF00FF",
        ["YellowGreen"] = "#9ACD32FF",
        ["Olive"] = "#808000FF",
        ["Teal"] = "#008080FF",
        ["DarkCyan"] = "#008B8BFF",
        ["Turquoise"] = "#40E0D0FF",
        ["LightYellow"] = "#FFFFE0FF",
        ["Goldenrod"] = "#DAA520FF",
        ["Khaki"] = "#F0E68CFF",
        ["SaddleBrown"] = "#8B4513FF",
        ["Sienna"] = "#A0522DFF",
        ["Chocolate"] = "#D2691EFF",
        ["Peru"] = "#CD853FFF",
        ["SandyBrown"] = "#F4A460FF",
        ["RosyBrown"] = "#BC8F8FFF",
        ["BurlyWood"] = "#DEB887FF",
        ["BlanchedAlmond"] = "#FFEBCDFF",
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
        public List<string> Pseudos = [];
        public List<StyleSelectorParentDto> Parents = [];
        public bool HasUnresolvedFilter;

        public StyleSelectorParentDto ToParentDto() => new(
            ElementType: ElementType,
            Classes: Classes.Distinct(StringComparer.Ordinal).ToList(),
            Identifier: Identifier,
            Pseudos: Pseudos.Count > 0 ? Pseudos.Distinct(StringComparer.Ordinal).ToList() : null
        );
    }

    private sealed class StyleFileParseResult
    {
        public required string SourceFile { get; init; }
        public string ThemeName { get; set; } = "Default";
        public bool IsCustomControlInline { get; set; }
        public List<StyleRuleDto> Rules { get; } = [];
    }

    private sealed record ParsedRuleProp(string Name, ExpressionSyntax ValueExpr);

    private sealed class EvalContext
    {
        public Dictionary<string, string> Strings { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Colors { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, float> Numbers { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, MutableStyleBox> StyleBoxes { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, ParsedFontRef> Fonts { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Textures { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, List<ParsedRuleProp>> StylePropertyLists { get; private init; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> FontFileLookup { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Func<string, string?> NormalizeTexturePath { get; init; } = p => p;

        public EvalContext CloneScope()
        {
            var copy = new EvalContext
            {
                Strings = new Dictionary<string, string>(Strings, StringComparer.Ordinal),
                Colors = new Dictionary<string, string>(Colors, StringComparer.Ordinal),
                Numbers = new Dictionary<string, float>(Numbers, StringComparer.Ordinal),
                StyleBoxes = new Dictionary<string, MutableStyleBox>(StringComparer.Ordinal),
                Fonts = new Dictionary<string, ParsedFontRef>(Fonts, StringComparer.Ordinal),
                Textures = new Dictionary<string, string>(Textures, StringComparer.Ordinal),
                StylePropertyLists = new Dictionary<string, List<ParsedRuleProp>>(StylePropertyLists, StringComparer.Ordinal),
                FontFileLookup = FontFileLookup,
                NormalizeTexturePath = NormalizeTexturePath,
            };
            foreach (var kv in StyleBoxes)
                copy.StyleBoxes[kv.Key] = kv.Value.Clone();
            return copy;
        }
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

            if (assign.Left is MemberAccessExpressionSyntax ma)
            {
                string? ctrlName = null;
                if (ma.Expression is IdentifierNameSyntax ctrlId)
                {
                    ctrlName = ctrlId.Identifier.Text;
                }
                else if (ma.Expression is MemberAccessExpressionSyntax inner &&
                         inner.Expression is ThisExpressionSyntax)
                {
                    ctrlName = inner.Name.Identifier.Text;
                }

                if (ctrlName == null || ctrlName.StartsWith('_') || !char.IsUpper(ctrlName[0]))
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
                        var col = TryEvalColor(assign.Right, localColors, localNumbers, localStrings);
                        if (col != null) hint.FontColor = col;
                    }
                }
                else if (propName is "ModulateSelfOverride" or "Modulate")
                {
                    var hint = GetOrAddHint(ctrlName);
                    if (hint.ModulateSelf == null)
                    {
                        var col = TryEvalColor(assign.Right, localColors, localNumbers, localStrings);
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

                    var ftlFiles = Directory.EnumerateFiles(langDir, "*.ftl", SearchOption.AllDirectories)
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    totalFiles += ftlFiles.Count;

                    var parsedPerFile = new List<(string Key, string Value)>[ftlFiles.Count];
                    Parallel.For(
                        0,
                        ftlFiles.Count,
                        new ParallelOptions { CancellationToken = token },
                        idx =>
                        {
                            try
                            {
                                parsedPerFile[idx] = ParseFtlFile(ftlFiles[idx]);
                            }
                            catch
                            {
                                parsedPerFile[idx] = [];
                            }
                        });

                    foreach (var batch in parsedPerFile)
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
            var globalNumbers = new Dictionary<string, float>(StringComparer.Ordinal);
            var globalTextures = new Dictionary<string, string>(StringComparer.Ordinal);
            var staticColorKeys = new HashSet<string>(StringComparer.Ordinal);
            var staticStringKeys = new HashSet<string>(StringComparer.Ordinal);
            var staticNumberKeys = new HashSet<string>(StringComparer.Ordinal);
            var staticTextureKeys = new HashSet<string>(StringComparer.Ordinal);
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
                    !text.Contains("StyleBoxEmpty", StringComparison.Ordinal) &&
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
            }

            // Несколько проходов для разрешения межфайловых ссылок на константы (цвета, строки, числа, текстуры)
            for (var pass = 0; pass < 4; pass++)
            {
                token.ThrowIfCancellationRequested();
                var prevCount = globalColors.Count + globalStrings.Count + globalNumbers.Count + globalTextures.Count;
                foreach (var (_, cu) in parsedTrees)
                {
                    CollectGlobalConstants(
                        cu,
                        globalColors, globalStrings, globalNumbers, globalTextures,
                        staticColorKeys, staticStringKeys, staticNumberKeys, staticTextureKeys);
                }
                var nextCount = globalColors.Count + globalStrings.Count + globalNumbers.Count + globalTextures.Count;
                if (nextCount == prevCount)
                    break;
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
                CollectStaticFonts(cu, globalStrings, globalNumbers, fontFiles, RegisterFont, staticFonts);
            }

            string? NormalizeTexturePath(string raw)
            {
                if (raw is "__white__" or "__transparent__")
                    return raw;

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
            var customControlInlineRules = new List<StyleRuleDto>();

            static bool IsBaseStyleFile(string relPath)
            {
                var name = Path.GetFileNameWithoutExtension(relPath);
                return name.Equals("StyleBase", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("BaseStyle", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CommonSheet", StringComparison.OrdinalIgnoreCase) ||
                       relPath.Contains("/Sheetlets/Base/", StringComparison.OrdinalIgnoreCase) ||
                       relPath.Contains("/Sheetlets/Common/", StringComparison.OrdinalIgnoreCase);
            }

            // Сначала разбираем базовые стили (StyleBase и т.п.), чтобы их классовые StyleBox и шрифты
            // наследовались производными темами (StyleNano, StyleSpace).
            var orderedTrees = parsedTrees
                .OrderBy(t => IsBaseStyleFile(t.RelativePath) ? 0
                            : Path.GetFileNameWithoutExtension(t.RelativePath).Contains("Nano", StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenBy(t => t.RelativePath, StringComparer.OrdinalIgnoreCase)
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
                foreach (var kv in globalNumbers) ctx.Numbers[kv.Key] = kv.Value;
                foreach (var kv in globalTextures) ctx.Textures[kv.Key] = kv.Value;
                foreach (var kv in sharedBaseTextures) ctx.Textures[kv.Key] = kv.Value;
                foreach (var kv in staticFonts) ctx.Fonts[kv.Key] = new ParsedFontRef { Path = kv.Value.Path, Size = kv.Value.Size };
                foreach (var kv in sharedBaseFonts) ctx.Fonts[kv.Key] = kv.Value;
                foreach (var kv in sharedBaseStyleBoxes) ctx.StyleBoxes[kv.Key] = kv.Value.Clone();

                var isBaseFile = IsBaseStyleFile(relPath);
                var fileResult = ExtractStylesFromCompilationUnit(
                    cu, relPath, ctx, RegisterFont,
                    exportBaseMembers: isBaseFile,
                    sharedBaseStyleBoxes, sharedBaseTextures, sharedBaseFonts);

                if (fileResult.Rules.Count == 0)
                    continue;

                if (fileResult.IsCustomControlInline)
                {
                    customControlInlineRules.AddRange(fileResult.Rules);
                    continue;
                }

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

            static bool IsCoreBaseTheme(string key) =>
                key.Contains("Base", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Common", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Robust", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Sheetlets: System", StringComparison.OrdinalIgnoreCase);

            static bool IsNanoTheme(string key) =>
                key.Contains("Nano", StringComparison.OrdinalIgnoreCase);

            static bool IsSecondaryVariantTheme(string key) =>
                key.Contains("Space", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Plasma", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Syndicate", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Material", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Retro", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Classic", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Old", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("Monochrome", StringComparison.OrdinalIgnoreCase);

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
                else if (!IsSecondaryVariantTheme(kv.Key) &&
                         themeSources.TryGetValue(kv.Key, out var src) &&
                         src.Contains("Sheetlets/", StringComparison.OrdinalIgnoreCase) &&
                         kv.Key.EndsWith("Sheetlet", StringComparison.OrdinalIgnoreCase))
                {
                    // Standalone sheetlets directly under Sheetlets/*.cs belong to the primary stylesheet
                    defaultNanoRules.AddRange(kv.Value);
                }
            }

            // Custom control ctor inline overrides only apply to their own non-generic control types
            foreach (var rule in customControlInlineRules)
            {
                if (rule.ElementType != null && !genericControlNames.Contains(rule.ElementType))
                    defaultNanoRules.Add(rule);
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
                .Concat(customControlInlineRules)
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

    private static ExpressionSyntax? GetPropertyValueExpr(PropertyDeclarationSyntax prop)
    {
        if (prop.Initializer?.Value != null)
            return prop.Initializer.Value;
        if (prop.ExpressionBody?.Expression != null)
            return prop.ExpressionBody.Expression;
        if (prop.AccessorList != null)
        {
            var getter = prop.AccessorList.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
            if (getter?.ExpressionBody?.Expression != null)
                return getter.ExpressionBody.Expression;
            if (getter?.Body?.Statements.Count == 1 && getter.Body.Statements[0] is ReturnStatementSyntax ret)
                return ret.Expression;
        }
        return null;
    }

    private static bool IsStaticOrReadOnly(SyntaxTokenList modifiers) =>
        modifiers.Any(SyntaxKind.ConstKeyword) ||
        modifiers.Any(SyntaxKind.StaticKeyword) ||
        modifiers.Any(SyntaxKind.ReadOnlyKeyword);

    private static void SetGlobalEntry(
        Dictionary<string, string> dict,
        HashSet<string> staticKeys,
        string? ownerClass,
        string name,
        string value,
        bool isStaticOrReadOnly)
    {
        if (ownerClass != null)
            dict[$"{ownerClass}.{name}"] = value;

        if (isStaticOrReadOnly)
        {
            dict[name] = value;
            staticKeys.Add(name);
        }
        else if (!staticKeys.Contains(name))
        {
            dict.TryAdd(name, value);
        }
    }

    private static void CollectGlobalConstants(
        CompilationUnitSyntax root,
        Dictionary<string, string> colors,
        Dictionary<string, string> strings,
        Dictionary<string, float> numbers,
        Dictionary<string, string> textures,
        HashSet<string> staticColorKeys,
        HashSet<string> staticStringKeys,
        HashSet<string> staticNumberKeys,
        HashSet<string> staticTextureKeys)
    {
        foreach (var typeDecl in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            var ownerClass = typeDecl.Identifier.Text;

            foreach (var member in typeDecl.Members)
            {
                if (member is FieldDeclarationSyntax field)
                {
                    var isStrong = IsStaticOrReadOnly(field.Modifiers);
                    foreach (var v in field.Declaration.Variables)
                    {
                        if (v.Initializer == null) continue;
                        var name = v.Identifier.Text;
                        var expr = v.Initializer.Value;

                        var numVal = TryEvalFloat(expr, numbers);
                        if (numVal.HasValue)
                        {
                            numbers[$"{ownerClass}.{name}"] = numVal.Value;
                            if (isStrong)
                            {
                                numbers[name] = numVal.Value;
                                staticNumberKeys.Add(name);
                            }
                            else if (!staticNumberKeys.Contains(name))
                            {
                                numbers.TryAdd(name, numVal.Value);
                            }
                            continue;
                        }

                        var strVal = TryEvalSimpleString(expr, strings);
                        if (strVal != null)
                        {
                            SetGlobalEntry(strings, staticStringKeys, ownerClass, name, strVal, isStrong);
                            if (strVal.Contains("/Textures/", StringComparison.OrdinalIgnoreCase) ||
                                strVal.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                            {
                                SetGlobalEntry(textures, staticTextureKeys, ownerClass, name, strVal, isStrong);
                            }
                            continue;
                        }

                        var colVal = TryEvalColor(expr, colors, numbers, strings);
                        if (colVal != null)
                        {
                            SetGlobalEntry(colors, staticColorKeys, ownerClass, name, colVal, isStrong);
                        }
                    }
                }
                else if (member is PropertyDeclarationSyntax prop)
                {
                    var expr = GetPropertyValueExpr(prop);
                    if (expr == null) continue;

                    var isStrong = IsStaticOrReadOnly(prop.Modifiers);
                    var name = prop.Identifier.Text;

                    var colVal = TryEvalColor(expr, colors, numbers, strings);
                    if (colVal != null)
                    {
                        SetGlobalEntry(colors, staticColorKeys, ownerClass, name, colVal, isStrong);
                        continue;
                    }

                    var strVal = TryEvalSimpleString(expr, strings);
                    if (strVal != null)
                    {
                        SetGlobalEntry(strings, staticStringKeys, ownerClass, name, strVal, isStrong);
                        if (strVal.Contains("/Textures/", StringComparison.OrdinalIgnoreCase) ||
                            strVal.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        {
                            SetGlobalEntry(textures, staticTextureKeys, ownerClass, name, strVal, isStrong);
                        }
                        continue;
                    }

                    var numVal = TryEvalFloat(expr, numbers);
                    if (numVal.HasValue)
                    {
                        numbers[$"{ownerClass}.{name}"] = numVal.Value;
                        if (isStrong)
                        {
                            numbers[name] = numVal.Value;
                            staticNumberKeys.Add(name);
                        }
                        else if (!staticNumberKeys.Contains(name))
                        {
                            numbers.TryAdd(name, numVal.Value);
                        }
                    }
                }
            }
        }
    }

    private static void CollectStaticFonts(
        CompilationUnitSyntax root,
        Dictionary<string, string> globalStrings,
        Dictionary<string, float> globalNumbers,
        Dictionary<string, string> fontFiles,
        Func<string, int, FontSpecDto> registerFont,
        Dictionary<string, FontSpecDto> staticFonts)
    {
        if (fontFiles.Count == 0) return;

        var tempCtx = new EvalContext { FontFileLookup = fontFiles };
        foreach (var kv in globalStrings) tempCtx.Strings[kv.Key] = kv.Value;
        foreach (var kv in globalNumbers) tempCtx.Numbers[kv.Key] = kv.Value;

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
        EvalContext fileCtx,
        Func<string, int, FontSpecDto> registerFont,
        bool exportBaseMembers,
        Dictionary<string, MutableStyleBox> sharedBaseStyleBoxes,
        Dictionary<string, string> sharedBaseTextures,
        Dictionary<string, ParsedFontRef> sharedBaseFonts)
    {
        var classes = root.DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();
        var fileStem = Path.GetFileNameWithoutExtension(relPath);
        var primaryClass = classes.FirstOrDefault(c =>
            c.BaseList?.Types.Any(bt =>
            {
                var tName = bt.Type.ToString();
                return tName.Contains("Style", StringComparison.Ordinal) ||
                       tName.Contains("Sheet", StringComparison.Ordinal) ||
                       tName.Contains("Theme", StringComparison.Ordinal);
            }) == true)
            ?? classes.FirstOrDefault(c => c.Identifier.Text.Equals(fileStem, StringComparison.OrdinalIgnoreCase))
            ?? classes.FirstOrDefault(c =>
                c.Identifier.Text.Contains("Style", StringComparison.OrdinalIgnoreCase) ||
                c.Identifier.Text.Contains("Sheet", StringComparison.OrdinalIgnoreCase) ||
                c.Identifier.Text.Contains("Theme", StringComparison.OrdinalIgnoreCase))
            ?? classes.FirstOrDefault();

        var result = new StyleFileParseResult
        {
            SourceFile = relPath,
            ThemeName = primaryClass?.Identifier.Text ?? fileStem
        };

        var handledNodes = new HashSet<SyntaxNode>();

        foreach (var cls in classes)
        {
            var className = cls.Identifier.Text;
            var classCtx = fileCtx.CloneScope();
            var classMemberNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in cls.Members)
            {
                if (member is FieldDeclarationSyntax f)
                {
                    foreach (var v in f.Declaration.Variables)
                        classMemberNames.Add(v.Identifier.Text);
                }
                else if (member is PropertyDeclarationSyntax p)
                {
                    classMemberNames.Add(p.Identifier.Text);
                }
            }

            // 1. Evaluate class-level fields and properties (fixed-point, no descent into methods/initializers)
            for (var pass = 0; pass < 3; pass++)
            {
                foreach (var member in cls.Members)
                {
                    if (member is FieldDeclarationSyntax field)
                    {
                        foreach (var v in field.Declaration.Variables)
                        {
                            if (v.Initializer == null) continue;
                            EvaluateAssignmentToSymbol(v.Identifier.Text, v.Initializer.Value, classCtx, className,
                                exportBaseMembers ? (sharedBaseStyleBoxes, sharedBaseTextures, sharedBaseFonts) : null);
                        }
                    }
                    else if (member is PropertyDeclarationSyntax prop)
                    {
                        var expr = GetPropertyValueExpr(prop);
                        if (expr != null)
                        {
                            EvaluateAssignmentToSymbol(prop.Identifier.Text, expr, classCtx, className,
                                exportBaseMembers ? (sharedBaseStyleBoxes, sharedBaseTextures, sharedBaseFonts) : null);
                        }
                    }
                }
            }

            // 2. Walk member bodies sequentially in isolated per-member scopes
            var baseExport = exportBaseMembers
                ? (className, classMemberNames, sharedBaseStyleBoxes, sharedBaseTextures, sharedBaseFonts)
                : ((string, HashSet<string>, Dictionary<string, MutableStyleBox>, Dictionary<string, string>, Dictionary<string, ParsedFontRef>)?)null;
            foreach (var member in cls.Members)
            {
                switch (member)
                {
                    case ConstructorDeclarationSyntax ctor:
                    {
                        var scope = classCtx.CloneScope();
                        if (ctor.Body != null)
                            WalkNodeSequential(ctor.Body, scope, relPath, registerFont, handledNodes, result.Rules, baseExport);
                        else if (ctor.ExpressionBody != null)
                            WalkNodeSequential(ctor.ExpressionBody.Expression, scope, relPath, registerFont, handledNodes, result.Rules, null);
                        break;
                    }

                    case MethodDeclarationSyntax method:
                    {
                        var scope = classCtx.CloneScope();
                        if (method.Body != null)
                            WalkNodeSequential(method.Body, scope, relPath, registerFont, handledNodes, result.Rules, null);
                        else if (method.ExpressionBody != null)
                            WalkNodeSequential(method.ExpressionBody.Expression, scope, relPath, registerFont, handledNodes, result.Rules, null);
                        break;
                    }

                    case PropertyDeclarationSyntax prop:
                    {
                        var scope = classCtx.CloneScope();
                        if (prop.Initializer != null)
                            WalkNodeSequential(prop.Initializer.Value, scope, relPath, registerFont, handledNodes, result.Rules, null);
                        if (prop.ExpressionBody != null)
                            WalkNodeSequential(prop.ExpressionBody.Expression, scope, relPath, registerFont, handledNodes, result.Rules, null);
                        if (prop.AccessorList != null)
                        {
                            foreach (var acc in prop.AccessorList.Accessors)
                            {
                                var accScope = scope.CloneScope();
                                if (acc.Body != null)
                                    WalkNodeSequential(acc.Body, accScope, relPath, registerFont, handledNodes, result.Rules, null);
                                else if (acc.ExpressionBody != null)
                                    WalkNodeSequential(acc.ExpressionBody.Expression, accScope, relPath, registerFont, handledNodes, result.Rules, null);
                            }
                        }
                        break;
                    }

                    case FieldDeclarationSyntax field:
                    {
                        foreach (var v in field.Declaration.Variables)
                        {
                            if (v.Initializer == null) continue;
                            var scope = classCtx.CloneScope();
                            WalkNodeSequential(v.Initializer.Value, scope, relPath, registerFont, handledNodes, result.Rules, null);
                        }
                        break;
                    }
                }
            }
        }

        // 3. Synthetic rules for custom controls setting StyleBoxOverride / PanelOverride / FontColorOverride on themselves in ctor
        if (result.Rules.Count == 0 && primaryClass != null)
        {
            ExtractCustomControlInlineRules(primaryClass, relPath, fileCtx, registerFont, result.Rules);
            if (result.Rules.Count > 0)
                result.IsCustomControlInline = true;
        }

        return result;
    }

    private static bool IsInsideHandledNode(SyntaxNode node, HashSet<SyntaxNode> handledNodes)
    {
        for (var curr = node.Parent; curr != null; curr = curr.Parent)
        {
            if (handledNodes.Contains(curr))
                return true;
        }
        return false;
    }

    private static bool LooksLikeStyleRuleImplicitArgs(SeparatedSyntaxList<ArgumentSyntax> args)
    {
        if (args.Count < 2) return false;
        var a0 = args[0].Expression;
        var a1 = args[1].Expression;

        var selLooksValid =
            a0 is ObjectCreationExpressionSyntax oc0 &&
            (oc0.Type.ToString().EndsWith("SelectorElement", StringComparison.Ordinal) ||
             oc0.Type.ToString().EndsWith("SelectorChild", StringComparison.Ordinal));

        if (!selLooksValid && a0 is InvocationExpressionSyntax inv0)
        {
            var chain = UnwindFluentChain(inv0);
            var rootName = chain.Count > 0 ? GetMethodShortName(chain[0].Expression) : string.Empty;
            selLooksValid = rootName is "Element" or "E" or "Child";
        }

        if (!selLooksValid) return false;

        return a1 is ArrayCreationExpressionSyntax
            or ImplicitArrayCreationExpressionSyntax
            or CollectionExpressionSyntax
            or IdentifierNameSyntax
            or ObjectCreationExpressionSyntax;
    }

    private static void WalkNodeSequential(
        SyntaxNode node,
        EvalContext ctx,
        string relPath,
        Func<string, int, FontSpecDto> registerFont,
        HashSet<SyntaxNode> handledNodes,
        List<StyleRuleDto> output,
        (string ClassName, HashSet<string> MemberNames, Dictionary<string, MutableStyleBox> Boxes, Dictionary<string, string> Texs, Dictionary<string, ParsedFontRef> Fonts)? exportTarget)
    {
        if (handledNodes.Contains(node) || IsInsideHandledNode(node, handledNodes))
            return;

        // Child blocks get an isolated scope so sibling blocks do not leak local variables
        if (node is BlockSyntax block)
        {
            var blockCtx = ctx.CloneScope();
            foreach (var stmt in block.Statements)
            {
                WalkNodeSequential(stmt, blockCtx, relPath, registerFont, handledNodes, output, exportTarget);
            }
            return;
        }

        if (node is VariableDeclaratorSyntax v && v.Initializer != null)
        {
            // First scan initializer for StyleRule expressions before evaluating variable assignment
            WalkNodeSequential(v.Initializer.Value, ctx, relPath, registerFont, handledNodes, output, null);
            EvaluateAssignmentToSymbol(v.Identifier.Text, v.Initializer.Value, ctx, null, null);
            return;
        }

        if (node is AssignmentExpressionSyntax assign)
        {
            // Skip object-initializer assignments (e.g. new StyleBoxFlat { BackgroundColor = ... })
            if (assign.Parent is InitializerExpressionSyntax)
                return;

            WalkNodeSequential(assign.Right, ctx, relPath, registerFont, handledNodes, output, null);
            ProcessAssignmentStatement(assign, ctx, exportTarget);
            return;
        }

        if (node is BaseObjectCreationExpressionSyntax objCreate)
        {
            var isExplicitRule = objCreate is ObjectCreationExpressionSyntax oc &&
                                 oc.Type.ToString().EndsWith("StyleRule", StringComparison.Ordinal);
            var isImplicitRule = objCreate is ImplicitObjectCreationExpressionSyntax &&
                                 objCreate.ArgumentList != null &&
                                 LooksLikeStyleRuleImplicitArgs(objCreate.ArgumentList.Arguments);

            if ((isExplicitRule || isImplicitRule) && objCreate.ArgumentList is { Arguments.Count: >= 2 } argList)
            {
                var selExpr = argList.Arguments[0].Expression;
                var propsExpr = argList.Arguments[1].Expression;
                foreach (var a in argList.Arguments)
                {
                    var name = a.NameColon?.Name.Identifier.Text;
                    if (string.Equals(name, "selector", StringComparison.OrdinalIgnoreCase)) selExpr = a.Expression;
                    else if (string.Equals(name, "properties", StringComparison.OrdinalIgnoreCase)) propsExpr = a.Expression;
                }

                var sel = ParseSelectorExpression(selExpr, ctx);
                var rule = BuildRuleFromPropertiesExpr(sel, propsExpr, relPath, ctx, registerFont);
                if (rule != null)
                {
                    output.Add(rule);
                    handledNodes.Add(objCreate);
                    return;
                }
            }

            // Do not recurse into StyleBox/Color/etc. object initializers as assignment statements
            if (objCreate is ObjectCreationExpressionSyntax ocOther)
            {
                var t = ocOther.Type.ToString();
                if (t.EndsWith("StyleBoxFlat", StringComparison.Ordinal) ||
                    t.EndsWith("StyleBoxTexture", StringComparison.Ordinal) ||
                    t.EndsWith("StyleBoxEmpty", StringComparison.Ordinal) ||
                    t.EndsWith("Color", StringComparison.Ordinal) ||
                    t.EndsWith("Thickness", StringComparison.Ordinal))
                {
                    return;
                }
            }
        }

        if (node is InvocationExpressionSyntax inv)
        {
            var isOutermostChain = !(inv.Parent is MemberAccessExpressionSyntax && inv.Parent.Parent is InvocationExpressionSyntax);
            if (isOutermostChain)
            {
                var rule = TryParseFluentStyleRule(inv, relPath, ctx, registerFont);
                if (rule != null)
                {
                    output.Add(rule);
                    handledNodes.Add(inv);
                    return;
                }
            }

            if (ProcessStyleBoxMutationCall(inv, ctx, exportTarget))
                return;
        }

        foreach (var child in node.ChildNodes())
        {
            WalkNodeSequential(child, ctx, relPath, registerFont, handledNodes, output, exportTarget);
        }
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
            // Ignore object-initializer assignments and assignments targeting child controls (e.g. ChildLabel.FontColorOverride = ...)
            if (assign.Parent is InitializerExpressionSyntax)
                continue;

            var leftName = assign.Left switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax ma when ma.Expression is ThisExpressionSyntax => ma.Name.Identifier.Text,
                _ => null
            };

            if (leftName == null)
                continue;

            if (leftName is "StyleBoxOverride" or "PanelOverride" && box == null)
            {
                box = TryEvalStyleBox(assign.Right, ctx);
            }
            else if (leftName == "FontColorOverride" && fontColor == null)
            {
                fontColor = TryEvalColor(assign.Right, ctx.Colors, ctx.Numbers, ctx.Strings);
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

    private static void EvaluateAssignmentToSymbol(
        string name,
        ExpressionSyntax expr,
        EvalContext ctx,
        string? ownerClass,
        (Dictionary<string, MutableStyleBox> Boxes, Dictionary<string, string> Texs, Dictionary<string, ParsedFontRef> Fonts)? exportBase)
    {
        var strVal = TryEvalSimpleString(expr, ctx.Strings);
        if (strVal != null)
        {
            ctx.Strings[name] = strVal;
            if (ownerClass != null) ctx.Strings[$"{ownerClass}.{name}"] = strVal;
            if (strVal.Contains("/Textures/", StringComparison.OrdinalIgnoreCase) ||
                strVal.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Textures[name] = strVal;
                if (ownerClass != null) ctx.Textures[$"{ownerClass}.{name}"] = strVal;
                if (exportBase.HasValue)
                {
                    exportBase.Value.Texs[name] = strVal;
                    if (ownerClass != null) exportBase.Value.Texs[$"{ownerClass}.{name}"] = strVal;
                }
            }
            return;
        }

        var numVal = TryEvalFloat(expr, ctx.Numbers);
        if (numVal.HasValue)
        {
            ctx.Numbers[name] = numVal.Value;
            if (ownerClass != null) ctx.Numbers[$"{ownerClass}.{name}"] = numVal.Value;
            return;
        }

        var colVal = TryEvalColor(expr, ctx.Colors, ctx.Numbers, ctx.Strings);
        if (colVal != null)
        {
            ctx.Colors[name] = colVal;
            if (ownerClass != null) ctx.Colors[$"{ownerClass}.{name}"] = colVal;
            return;
        }

        var texVal = TryEvalTexturePath(expr, ctx);
        if (texVal != null)
        {
            ctx.Textures[name] = texVal;
            if (ownerClass != null) ctx.Textures[$"{ownerClass}.{name}"] = texVal;
            if (exportBase.HasValue)
            {
                exportBase.Value.Texs[name] = texVal;
                if (ownerClass != null) exportBase.Value.Texs[$"{ownerClass}.{name}"] = texVal;
            }
            return;
        }

        var fontVal = TryEvalFont(expr, ctx);
        if (fontVal != null)
        {
            ctx.Fonts[name] = fontVal;
            if (ownerClass != null) ctx.Fonts[$"{ownerClass}.{name}"] = fontVal;
            if (exportBase.HasValue)
            {
                exportBase.Value.Fonts[name] = fontVal;
                if (ownerClass != null) exportBase.Value.Fonts[$"{ownerClass}.{name}"] = fontVal;
            }
            return;
        }

        var boxVal = TryEvalStyleBox(expr, ctx);
        if (boxVal != null)
        {
            ctx.StyleBoxes[name] = boxVal;
            if (ownerClass != null) ctx.StyleBoxes[$"{ownerClass}.{name}"] = boxVal.Clone();
            if (exportBase.HasValue)
            {
                exportBase.Value.Boxes[name] = boxVal.Clone();
                if (ownerClass != null) exportBase.Value.Boxes[$"{ownerClass}.{name}"] = boxVal.Clone();
            }
            return;
        }

        var propList = TryExtractStylePropertyList(expr, ctx);
        if (propList != null && propList.Count > 0)
        {
            ctx.StylePropertyLists[name] = propList;
        }
    }

    private static List<ParsedRuleProp>? TryExtractStylePropertyList(ExpressionSyntax expr, EvalContext ctx)
    {
        if (expr is not (ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or CollectionExpressionSyntax or ObjectCreationExpressionSyntax))
            return null;

        var list = new List<ParsedRuleProp>();
        foreach (var creation in expr.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            if (creation is ObjectCreationExpressionSyntax oc &&
                oc.Type.ToString().EndsWith("StyleProperty", StringComparison.Ordinal) == false)
            {
                continue;
            }

            var args = creation.ArgumentList?.Arguments;
            if (args == null || args.Value.Count < 2)
                continue;

            var propName = TryEvalSimpleString(args.Value[0].Expression, ctx.Strings);
            if (propName != null)
                list.Add(new ParsedRuleProp(propName, args.Value[1].Expression));
        }

        return list.Count > 0 ? list : null;
    }

    private static void ProcessAssignmentStatement(
        AssignmentExpressionSyntax assign,
        EvalContext ctx,
        (string ClassName, HashSet<string> MemberNames, Dictionary<string, MutableStyleBox> Boxes, Dictionary<string, string> Texs, Dictionary<string, ParsedFontRef> Fonts)? exportTarget)
    {
        if (assign.Left is MemberAccessExpressionSyntax ma)
        {
            var idName = ma.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                MemberAccessExpressionSyntax inner when inner.Expression is ThisExpressionSyntax => inner.Name.Identifier.Text,
                _ => null
            };
            if (idName != null && ctx.StyleBoxes.TryGetValue(idName, out var box))
            {
                ApplyStyleBoxProperty(box, ma.Name.Identifier.Text, assign.Right, ctx);
                if (exportTarget.HasValue && exportTarget.Value.MemberNames.Contains(idName))
                {
                    exportTarget.Value.Boxes[idName] = box.Clone();
                    exportTarget.Value.Boxes[$"{exportTarget.Value.ClassName}.{idName}"] = box.Clone();
                }
                return;
            }
        }

        if (assign.Left is IdentifierNameSyntax leftId)
        {
            var shouldExport = exportTarget.HasValue && exportTarget.Value.MemberNames.Contains(leftId.Identifier.Text);
            EvaluateAssignmentToSymbol(
                leftId.Identifier.Text, assign.Right, ctx,
                shouldExport ? exportTarget!.Value.ClassName : null,
                shouldExport ? (exportTarget!.Value.Boxes, exportTarget.Value.Texs, exportTarget.Value.Fonts) : null);
        }
    }

    private static bool ProcessStyleBoxMutationCall(
        InvocationExpressionSyntax inv,
        EvalContext ctx,
        (string ClassName, HashSet<string> MemberNames, Dictionary<string, MutableStyleBox> Boxes, Dictionary<string, string> Texs, Dictionary<string, ParsedFontRef> Fonts)? exportTarget)
    {
        if (inv.Expression is not MemberAccessExpressionSyntax ma)
            return false;

        var idName = ma.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax inner when inner.Expression is ThisExpressionSyntax => inner.Name.Identifier.Text,
            _ => null
        };
        if (idName == null)
            return false;

        if (!ctx.StyleBoxes.TryGetValue(idName, out var box))
            return false;

        var method = ma.Name.Identifier.Text;
        var args = inv.ArgumentList.Arguments;
        if (args.Count < 2)
            return false;

        var marginMask = args[0].Expression.ToString();
        var value = TryEvalFloat(args[1].Expression, ctx.Numbers);
        if (!value.HasValue)
            return false;

        var mutated = false;
        if (method == "SetPatchMargin")
        {
            ApplyMarginMask(marginMask, value.Value,
                v => box.PatchTop = v, v => box.PatchRight = v,
                v => box.PatchBottom = v, v => box.PatchLeft = v);
            mutated = true;
        }
        else if (method == "SetContentMarginOverride")
        {
            ApplyMarginMask(marginMask, value.Value,
                v => box.PaddingTop = v, v => box.PaddingRight = v,
                v => box.PaddingBottom = v, v => box.PaddingLeft = v);
            mutated = true;
        }

        if (mutated && exportTarget.HasValue && exportTarget.Value.MemberNames.Contains(idName))
        {
            exportTarget.Value.Boxes[idName] = box.Clone();
            exportTarget.Value.Boxes[$"{exportTarget.Value.ClassName}.{idName}"] = box.Clone();
        }
        return mutated;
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
        MutableStyleBox? inactiveStyleBox = null;
        MutableStyleBox? foregroundStyleBox = null;
        string? fontColor = null;
        string? inactiveFontColor = null;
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
                    foreach (var arg in args)
                    {
                        var ps = TryEvalSimpleString(arg.Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(ps))
                            sel.Pseudos.Add(ps);
                        else
                            sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "Parent":
                    if (args.Count > 0)
                    {
                        var pSel = ParseSelectorExpression(args[0].Expression, ctx);
                        sel.Parents.Insert(0, pSel.ToParentDto());
                        if (pSel.Parents.Count > 0)
                            sel.Parents.InsertRange(1, pSel.Parents);
                        if (pSel.HasUnresolvedFilter) sel.HasUnresolvedFilter = true;
                    }
                    break;

                case "ParentOf" or "Child":
                    if (sel.ElementType != null || sel.Classes.Count > 0 || sel.Identifier != null || sel.Pseudos.Count > 0)
                    {
                        sel.Parents.Insert(0, sel.ToParentDto());
                        sel.ElementType = null;
                        sel.Classes = [];
                        sel.Identifier = null;
                        sel.Pseudos = [];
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
                        sel.Pseudos.AddRange(childSel.Pseudos);
                        if (childSel.Parents.Count > 0)
                            sel.Parents.InsertRange(0, childSel.Parents);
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
                                ref styleBox, ref inactiveStyleBox, ref foregroundStyleBox,
                                ref fontColor, ref inactiveFontColor, ref modulateSelf,
                                ref fontSpec, ref texturePath, ref hasAnyProp);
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
                        var col = TryEvalColor(args[0].Expression, ctx.Colors, ctx.Numbers, ctx.Strings);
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
                        var col = TryEvalColor(args[0].Expression, ctx.Colors, ctx.Numbers, ctx.Strings);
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

        return BuildStyleRuleDto(
            sel, styleBox, inactiveStyleBox, foregroundStyleBox,
            fontColor, inactiveFontColor, modulateSelf, fontSpec, texturePath, relPath);
    }

    private static StyleRuleDto BuildStyleRuleDto(
        SelectorBuilder sel,
        MutableStyleBox? styleBox,
        MutableStyleBox? inactiveStyleBox,
        MutableStyleBox? foregroundStyleBox,
        string? fontColor,
        string? inactiveFontColor,
        string? modulateSelf,
        FontSpecDto? fontSpec,
        string? texturePath,
        string relPath)
    {
        var distinctPseudos = sel.Pseudos.Distinct(StringComparer.Ordinal).ToList();
        var directParent = sel.Parents.Count > 0 ? sel.Parents[0] : null;
        return new StyleRuleDto(
            ElementType: sel.ElementType,
            Classes: sel.Classes.Distinct(StringComparer.Ordinal).ToList(),
            Pseudo: distinctPseudos.Count > 0 ? distinctPseudos[0] : null,
            ParentElementType: directParent?.ElementType,
            ParentClasses: directParent?.Classes ?? [],
            StyleBox: styleBox?.ToDto(),
            FontColor: fontColor,
            ModulateSelf: modulateSelf,
            Font: fontSpec,
            SourceFile: relPath,
            Identifier: sel.Identifier,
            TexturePath: texturePath,
            Pseudos: distinctPseudos.Count > 0 ? distinctPseudos : null,
            ParentIdentifier: directParent?.Identifier,
            ParentPseudos: directParent?.Pseudos,
            Parents: sel.Parents.Count > 0 ? sel.Parents : null,
            InactiveStyleBox: inactiveStyleBox?.ToDto(),
            InactiveFontColor: inactiveFontColor,
            ForegroundStyleBox: foregroundStyleBox?.ToDto()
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
        MutableStyleBox? inactiveStyleBox = null;
        MutableStyleBox? foregroundStyleBox = null;
        string? fontColor = null;
        string? inactiveFontColor = null;
        string? modulateSelf = null;
        FontSpecDto? fontSpec = null;
        string? texturePath = null;
        var hasAnyProp = false;

        if (propsExpr is IdentifierNameSyntax propListId &&
            ctx.StylePropertyLists.TryGetValue(propListId.Identifier.Text, out var savedProps))
        {
            foreach (var p in savedProps)
            {
                ApplyRuleProperty(p.Name, p.ValueExpr, ctx, registerFont,
                    ref styleBox, ref inactiveStyleBox, ref foregroundStyleBox,
                    ref fontColor, ref inactiveFontColor, ref modulateSelf,
                    ref fontSpec, ref texturePath, ref hasAnyProp);
            }
        }
        else if (propsExpr is CollectionExpressionSyntax colProps)
        {
            foreach (var elem in colProps.Elements)
            {
                if (elem is SpreadElementSyntax spread &&
                    spread.Expression is IdentifierNameSyntax spId &&
                    ctx.StylePropertyLists.TryGetValue(spId.Identifier.Text, out var spProps))
                {
                    foreach (var p in spProps)
                    {
                        ApplyRuleProperty(p.Name, p.ValueExpr, ctx, registerFont,
                            ref styleBox, ref inactiveStyleBox, ref foregroundStyleBox,
                            ref fontColor, ref inactiveFontColor, ref modulateSelf,
                            ref fontSpec, ref texturePath, ref hasAnyProp);
                    }
                }
                else if (elem is ExpressionElementSyntax exprElem &&
                         exprElem.Expression is BaseObjectCreationExpressionSyntax creation &&
                         (creation is not ObjectCreationExpressionSyntax oc ||
                          oc.Type.ToString().EndsWith("StyleProperty", StringComparison.Ordinal)) &&
                         creation.ArgumentList is { Arguments.Count: >= 2 } args)
                {
                    var propName = TryEvalSimpleString(args.Arguments[0].Expression, ctx.Strings);
                    if (propName != null)
                    {
                        ApplyRuleProperty(propName, args.Arguments[1].Expression, ctx, registerFont,
                            ref styleBox, ref inactiveStyleBox, ref foregroundStyleBox,
                            ref fontColor, ref inactiveFontColor, ref modulateSelf,
                            ref fontSpec, ref texturePath, ref hasAnyProp);
                    }
                }
            }
        }
        else
        {
            foreach (var creation in propsExpr.DescendantNodesAndSelf().OfType<BaseObjectCreationExpressionSyntax>())
            {
                if (creation is ObjectCreationExpressionSyntax oc &&
                    oc.Type.ToString().EndsWith("StyleProperty", StringComparison.Ordinal) == false)
                {
                    continue;
                }

                var args = creation.ArgumentList?.Arguments;
                if (args == null || args.Value.Count < 2)
                    continue;

                var propName = TryEvalSimpleString(args.Value[0].Expression, ctx.Strings);
                if (propName == null)
                    continue;

                ApplyRuleProperty(propName, args.Value[1].Expression, ctx, registerFont,
                    ref styleBox, ref inactiveStyleBox, ref foregroundStyleBox,
                    ref fontColor, ref inactiveFontColor, ref modulateSelf,
                    ref fontSpec, ref texturePath, ref hasAnyProp);
            }
        }

        if (!hasAnyProp)
            return null;

        return BuildStyleRuleDto(
            sel, styleBox, inactiveStyleBox, foregroundStyleBox,
            fontColor, inactiveFontColor, modulateSelf, fontSpec, texturePath, relPath);
    }

    private static void ApplyRuleProperty(
        string propName,
        ExpressionSyntax valExpr,
        EvalContext ctx,
        Func<string, int, FontSpecDto> registerFont,
        ref MutableStyleBox? styleBox,
        ref MutableStyleBox? inactiveStyleBox,
        ref MutableStyleBox? foregroundStyleBox,
        ref string? fontColor,
        ref string? inactiveFontColor,
        ref string? modulateSelf,
        ref FontSpecDto? fontSpec,
        ref string? texturePath,
        ref bool hasAnyProp)
    {
        switch (propName)
        {
            case "panel" or "stylebox" or "background" or "tab-stylebox":
            {
                var box = TryEvalStyleBox(valExpr, ctx);
                if (box != null)
                {
                    styleBox = box;
                    hasAnyProp = true;
                }
                break;
            }
            case "tab-stylebox-inactive":
            {
                var box = TryEvalStyleBox(valExpr, ctx);
                if (box != null)
                {
                    inactiveStyleBox = box;
                    hasAnyProp = true;
                }
                break;
            }
            case "foreground" or "fill":
            {
                var box = TryEvalStyleBox(valExpr, ctx);
                if (box != null)
                {
                    foregroundStyleBox = box;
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
                var col = TryEvalColor(valExpr, ctx.Colors, ctx.Numbers, ctx.Strings);
                if (col != null)
                {
                    fontColor = col;
                    hasAnyProp = true;
                }
                break;
            }
            case "tab-font-color-inactive":
            {
                var col = TryEvalColor(valExpr, ctx.Colors, ctx.Numbers, ctx.Strings);
                if (col != null)
                {
                    inactiveFontColor = col;
                    hasAnyProp = true;
                }
                break;
            }
            case "modulate-self":
            {
                var col = TryEvalColor(valExpr, ctx.Colors, ctx.Numbers, ctx.Strings);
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
                    ExpressionSyntax? typeArg = null;
                    ExpressionSyntax? classesArg = null;
                    ExpressionSyntax? idArg = null;
                    ExpressionSyntax? pseudoArg = null;

                    for (var idx = 0; idx < args.Value.Count; idx++)
                    {
                        var arg = args.Value[idx];
                        var name = arg.NameColon?.Name.Identifier.Text;
                        if (string.Equals(name, "type", StringComparison.OrdinalIgnoreCase)) typeArg = arg.Expression;
                        else if (string.Equals(name, "classes", StringComparison.OrdinalIgnoreCase)) classesArg = arg.Expression;
                        else if (string.Equals(name, "identifier", StringComparison.OrdinalIgnoreCase)) idArg = arg.Expression;
                        else if (string.Equals(name, "pseudoClasses", StringComparison.OrdinalIgnoreCase)) pseudoArg = arg.Expression;
                        else if (name == null)
                        {
                            if (idx == 0) typeArg = arg.Expression;
                            else if (idx == 1) classesArg = arg.Expression;
                            else if (idx == 2) idArg = arg.Expression;
                            else if (idx == 3) pseudoArg = arg.Expression;
                        }
                    }

                    if (typeArg != null && !IsNullLiteral(typeArg))
                        sel.ElementType = TryEvalTypeOfName(typeArg);

                    if (classesArg != null && !IsNullLiteral(classesArg))
                    {
                        var classes = TryEvalStringCollection(classesArg, ctx.Strings, out var hadUnresolvedCls);
                        sel.Classes.AddRange(classes);
                        if (hadUnresolvedCls) sel.HasUnresolvedFilter = true;
                    }

                    if (idArg != null && !IsNullLiteral(idArg))
                    {
                        var idVal = TryEvalSimpleString(idArg, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(idVal)) sel.Identifier = idVal;
                        else sel.HasUnresolvedFilter = true;
                    }

                    if (pseudoArg != null && !IsNullLiteral(pseudoArg))
                    {
                        var pseudos = TryEvalStringCollection(pseudoArg, ctx.Strings, out var hadUnresolvedPs);
                        sel.Pseudos.AddRange(pseudos);
                        if (hadUnresolvedPs) sel.HasUnresolvedFilter = true;
                    }
                }
                return sel;
            }

            if (typeName.EndsWith("SelectorChild", StringComparison.Ordinal))
            {
                ExpressionSyntax? parentExpr = null;
                ExpressionSyntax? childExpr = null;

                if (oc.ArgumentList?.Arguments is { Count: >= 2 } scArgs)
                {
                    for (var idx = 0; idx < scArgs.Count; idx++)
                    {
                        var a = scArgs[idx];
                        var name = a.NameColon?.Name.Identifier.Text;
                        if (string.Equals(name, "parent", StringComparison.OrdinalIgnoreCase)) parentExpr = a.Expression;
                        else if (string.Equals(name, "child", StringComparison.OrdinalIgnoreCase)) childExpr = a.Expression;
                        else if (name == null)
                        {
                            if (idx == 0) parentExpr = a.Expression;
                            else if (idx == 1) childExpr = a.Expression;
                        }
                    }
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
                    sel.Parents.Add(pSel.ToParentDto());
                    if (pSel.Parents.Count > 0)
                        sel.Parents.AddRange(pSel.Parents);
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
                else if (method == "Pseudo")
                {
                    foreach (var a in args)
                    {
                        var psVal = TryEvalSimpleString(a.Expression, ctx.Strings);
                        if (!string.IsNullOrWhiteSpace(psVal)) sel.Pseudos.Add(psVal);
                        else sel.HasUnresolvedFilter = true;
                    }
                }
                else if (method == "Parent" && args.Count > 0)
                {
                    var pSel = ParseSelectorExpression(args[0].Expression, ctx);
                    sel.Parents.Insert(0, pSel.ToParentDto());
                    if (pSel.Parents.Count > 0)
                        sel.Parents.InsertRange(1, pSel.Parents);
                    if (pSel.HasUnresolvedFilter) sel.HasUnresolvedFilter = true;
                }
                else if (method is "ParentOf" or "Child")
                {
                    if (sel.ElementType != null || sel.Classes.Count > 0 || sel.Identifier != null || sel.Pseudos.Count > 0)
                    {
                        sel.Parents.Insert(0, sel.ToParentDto());
                        sel.ElementType = null;
                        sel.Classes = [];
                        sel.Identifier = null;
                        sel.Pseudos = [];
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
                        sel.Pseudos.AddRange(childSel.Pseudos);
                        if (childSel.Parents.Count > 0)
                            sel.Parents.InsertRange(0, childSel.Parents);
                        if (childSel.HasUnresolvedFilter) sel.HasUnresolvedFilter = true;
                    }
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

        // Empty arrays / collection expressions (Array.Empty<string>(), new string[0], [])
        if (expr is CollectionExpressionSyntax ce && ce.Elements.Count == 0)
            return list;
        if (expr is InvocationExpressionSyntax emptyInv &&
            GetMethodShortName(emptyInv.Expression) == "Empty")
            return list;
        if (expr is ArrayCreationExpressionSyntax ace &&
            (ace.Initializer == null || ace.Initializer.Expressions.Count == 0))
            return list;

        var single = TryEvalSimpleString(expr, knownStrings);
        if (single != null)
        {
            list.Add(single);
            return list;
        }

        var sawElements = false;
        if (expr is CollectionExpressionSyntax colExpr)
        {
            foreach (var elem in colExpr.Elements)
            {
                if (elem is ExpressionElementSyntax exprElem)
                {
                    sawElements = true;
                    var s = TryEvalSimpleString(exprElem.Expression, knownStrings);
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add(s);
                    else
                        hadUnresolved = true;
                }
            }
            return list;
        }

        foreach (var item in expr.DescendantNodes().OfType<ExpressionSyntax>())
        {
            if (item.Parent is InitializerExpressionSyntax)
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

        if (expr is MemberAccessExpressionSyntax ma)
        {
            if (ctx.StyleBoxes.TryGetValue(ma.ToString(), out var qualBox))
                return qualBox.Clone();
            if (ctx.StyleBoxes.TryGetValue(ma.Name.Identifier.Text, out var memberBox))
                return memberBox.Clone();
        }

        if (expr is ObjectCreationExpressionSyntax oc)
        {
            var typeName = oc.Type.ToString();
            if (typeName.EndsWith("StyleBoxEmpty", StringComparison.Ordinal))
            {
                return new MutableStyleBox { Kind = "empty" };
            }

            if (typeName.EndsWith("StyleBoxFlat", StringComparison.Ordinal))
            {
                MutableStyleBox box;
                if (oc.ArgumentList?.Arguments.Count > 0)
                {
                    var arg0 = oc.ArgumentList.Arguments[0].Expression;
                    if (TryEvalStyleBox(arg0, ctx) is { } baseFlat)
                    {
                        box = baseFlat.Clone();
                        box.Kind = "flat";
                    }
                    else
                    {
                        box = new MutableStyleBox { Kind = "flat" };
                        var bg = TryEvalColor(arg0, ctx.Colors, ctx.Numbers, ctx.Strings);
                        if (bg != null) box.BackgroundColor = bg;
                    }
                }
                else
                {
                    box = new MutableStyleBox { Kind = "flat" };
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
                    if (inv.ArgumentList.Arguments.Count == 1 &&
                        TryEvalThickness(inv.ArgumentList.Arguments[0].Expression, ctx.Numbers) is { } thick)
                    {
                        box.PatchLeft = thick.L;
                        box.PatchTop = thick.T;
                        box.PatchRight = thick.R;
                        box.PatchBottom = thick.B;
                        return box;
                    }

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
                    var col = TryEvalColor(arg.Expression, ctx.Colors, ctx.Numbers, ctx.Strings);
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
                box.BackgroundColor = TryEvalColor(valExpr, ctx.Colors, ctx.Numbers, ctx.Strings) ?? box.BackgroundColor;
                break;

            case "BorderColor":
                box.BorderColor = TryEvalColor(valExpr, ctx.Colors, ctx.Numbers, ctx.Strings) ?? box.BorderColor;
                break;

            case "Modulate":
                box.Modulate = TryEvalColor(valExpr, ctx.Colors, ctx.Numbers, ctx.Strings) ?? box.Modulate;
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
            var full = ma.ToString();
            if (full is "Texture.White" or "Robust.Client.Graphics.Texture.White")
                return "__white__";
            if (full is "Texture.Transparent" or "Robust.Client.Graphics.Texture.Transparent")
                return "__transparent__";
            if (ctx.Textures.TryGetValue(full, out var tFull))
                return ctx.NormalizeTexturePath(tFull);
            if (ctx.Textures.TryGetValue(ma.Name.Identifier.Text, out var tShort))
                return ctx.NormalizeTexturePath(tShort);
        }

        if (expr is InvocationExpressionSyntax inv)
        {
            var m = GetMethodShortName(inv.Expression);
            if (m is "GetTexture" or "GetResource" or "GetTextureOrNull" or "ResolveTexture" or "ResolveTextureOrNull" or "Sprite" &&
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

    private static string? TryEvalColor(
        ExpressionSyntax expr,
        Dictionary<string, string> knownColors,
        Dictionary<string, float>? knownNums = null,
        Dictionary<string, string>? knownStrings = null)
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

            if (m == "FromHex" && args.Count >= 1)
            {
                var hexStr = args[0].Expression is LiteralExpressionSyntax hexLit &&
                             hexLit.IsKind(SyntaxKind.StringLiteralExpression)
                    ? hexLit.Token.ValueText
                    : (knownStrings != null ? TryEvalSimpleString(args[0].Expression, knownStrings) : null);
                if (hexStr != null)
                    return NormalizeHexColor(hexStr);
            }

            if (m == "WithAlpha" && inv.Expression is MemberAccessExpressionSyntax maInner && args.Count >= 1)
            {
                var baseCol = TryEvalColor(maInner.Expression, knownColors, knownNums, knownStrings);
                var alpha = TryEvalFloat(args[0].Expression, knownNums);
                if (baseCol != null && alpha.HasValue)
                    return ApplyAlphaToHex(baseCol, alpha.Value);
            }

            if (m is "FromBytes" or "FromBytesSrgb" && args.Count is 3 or 4)
            {
                var vals = args.Select(a => TryEvalFloat(a.Expression, knownNums)).ToArray();
                if (vals.All(v => v.HasValue))
                {
                    var r = (byte)Math.Clamp((int)Math.Round(vals[0]!.Value), 0, 255);
                    var g = (byte)Math.Clamp((int)Math.Round(vals[1]!.Value), 0, 255);
                    var b = (byte)Math.Clamp((int)Math.Round(vals[2]!.Value), 0, 255);
                    var a = vals.Length == 4 ? (byte)Math.Clamp((int)Math.Round(vals[3]!.Value), 0, 255) : (byte)255;
                    return $"#{r:X2}{g:X2}{b:X2}{a:X2}";
                }
            }

            if (m is "FromSrgb" or "FromHsv" && args.Count >= 1)
            {
                var inner = TryEvalColor(args[0].Expression, knownColors, knownNums, knownStrings);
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
                    .Select(a => TryEvalFloat(a.Expression, knownNums))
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
            if (lit.Token.Value != null)
            {
                try
                {
                    return Convert.ToSingle(lit.Token.Value, CultureInfo.InvariantCulture);
                }
                catch
                {
                    // Fall back to raw text parsing
                }
            }
            var raw = lit.Token.ValueText.Replace("_", string.Empty).TrimEnd('f', 'F', 'd', 'D', 'm', 'M');
            if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                return f;
        }

        if (expr is ParenthesizedExpressionSyntax paren)
            return TryEvalFloat(paren.Expression, knownNums);

        if (expr is CastExpressionSyntax cast)
            return TryEvalFloat(cast.Expression, knownNums);

        if (expr is PrefixUnaryExpressionSyntax prefix)
        {
            if (prefix.IsKind(SyntaxKind.UnaryMinusExpression))
            {
                var inner = TryEvalFloat(prefix.Operand, knownNums);
                return inner.HasValue ? -inner.Value : null;
            }
            if (prefix.IsKind(SyntaxKind.UnaryPlusExpression))
                return TryEvalFloat(prefix.Operand, knownNums);
        }

        if (expr is BinaryExpressionSyntax bin)
        {
            var l = TryEvalFloat(bin.Left, knownNums);
            var r = TryEvalFloat(bin.Right, knownNums);
            if (l.HasValue && r.HasValue)
            {
                return bin.Kind() switch
                {
                    SyntaxKind.AddExpression => l.Value + r.Value,
                    SyntaxKind.SubtractExpression => l.Value - r.Value,
                    SyntaxKind.MultiplyExpression => l.Value * r.Value,
                    SyntaxKind.DivideExpression when Math.Abs(r.Value) > float.Epsilon => l.Value / r.Value,
                    _ => null
                };
            }
        }

        if (expr is IdentifierNameSyntax id && knownNums != null && knownNums.TryGetValue(id.Identifier.Text, out var n))
            return n;

        if (expr is MemberAccessExpressionSyntax ma && knownNums != null)
        {
            if (knownNums.TryGetValue(ma.ToString(), out var qual)) return qual;
            if (knownNums.TryGetValue(ma.Name.Identifier.Text, out var shortNum)) return shortNum;
        }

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

namespace SS14XamlEditor.Backend.Models;

public sealed record LocalizationIndexDto(
    bool IsReady,
    bool IsScanning,
    List<string> AvailableLocales,
    int TotalFilesCount,
    int TotalKeysCount,
    long ElapsedMs,
    string? Error
);

public sealed record LocalizationBundleDto(
    string Locale,
    int KeysCount,
    Dictionary<string, string> Entries
);

public sealed record ResolveLocalizationRequest(
    string Locale,
    List<string> Keys
);

public sealed record StyleBoxDto(
    string Kind,
    string? BackgroundColor = null,
    string? BorderColor = null,
    float? BorderTop = null,
    float? BorderRight = null,
    float? BorderBottom = null,
    float? BorderLeft = null,
    float? PaddingTop = null,
    float? PaddingRight = null,
    float? PaddingBottom = null,
    float? PaddingLeft = null,
    string? TexturePath = null,
    string? Modulate = null,
    float? PatchTop = null,
    float? PatchRight = null,
    float? PatchBottom = null,
    float? PatchLeft = null
);

public sealed record FontSpecDto(
    string Path,
    int Size,
    string FamilyName
);

public sealed record StyleSelectorParentDto(
    string? ElementType,
    List<string> Classes,
    string? Identifier = null,
    List<string>? Pseudos = null
);

public sealed record StyleRuleDto(
    string? ElementType,
    List<string> Classes,
    string? Pseudo,
    string? ParentElementType,
    List<string> ParentClasses,
    StyleBoxDto? StyleBox,
    string? FontColor,
    string? ModulateSelf,
    FontSpecDto? Font,
    string? SourceFile,
    string? Identifier = null,
    string? TexturePath = null,
    List<string>? Pseudos = null,
    string? ParentIdentifier = null,
    List<string>? ParentPseudos = null,
    List<StyleSelectorParentDto>? Parents = null,
    StyleBoxDto? InactiveStyleBox = null,
    string? InactiveFontColor = null,
    StyleBoxDto? ForegroundStyleBox = null
);

public sealed record StylesheetThemeDto(
    string Name,
    string? SourceFile,
    List<StyleRuleDto> Rules
);

public sealed record StylesCatalogDto(
    bool IsReady,
    bool IsScanning,
    int ScannedFilesCount,
    int RulesCount,
    long ElapsedMs,
    string? Error,
    List<FontSpecDto> Fonts,
    List<StylesheetThemeDto> Themes,
    Dictionary<string, string> StaticColors,
    Dictionary<string, FontSpecDto> StaticFonts
);

public sealed record RsiMetaDto(
    string RsiPath,
    string? SelectedState,
    string? ImageUrl,
    int FrameWidth,
    int FrameHeight,
    List<string> States
);

public sealed record ControlHintDto(
    string? SetSize = null,
    string? MinSize = null,
    string? SetWidth = null,
    string? SetHeight = null,
    string? MinWidth = null,
    string? MinHeight = null,
    string? Text = null,
    string? FontColor = null,
    string? ModulateSelf = null,
    FontSpecDto? Font = null
);

public sealed record CodeBehindHintsDto(
    FontSpecDto? TitleFont,
    string? TitleText,
    Dictionary<string, ControlHintDto> Controls
);

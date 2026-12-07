namespace SS14XamlEditor.Backend.Models;

public sealed record ControlPropertyDto(
    string Name,
    string TypeName,
    string ValueKind,
    string? EnumKey,
    bool IsAttached,
    string? OwnerType
);

public sealed record ControlEventDto(
    string Name,
    string HandlerType
);

public sealed record ControlInfoDto(
    string Name,
    string FullName,
    string Namespace,
    string? BaseType,
    bool IsAbstract,
    string? SourceFile,
    List<ControlPropertyDto> Properties,
    List<ControlPropertyDto> AttachedProperties,
    List<ControlEventDto> Events
);

public sealed record ControlCatalogDto(
    bool IsReady,
    bool IsScanning,
    int ScannedFilesCount,
    int ControlsCount,
    int EnumsCount,
    long ElapsedMs,
    string? Error,
    Dictionary<string, List<string>> Enums,
    List<string> DefaultXmlnsNamespaces,
    List<ControlInfoDto> Controls
);
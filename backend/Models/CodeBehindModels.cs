namespace SS14XamlEditor.Backend.Models;

public sealed record CodeBehindEventOptionDto(
    string ControlName,
    string ControlType,
    string EventName,
    string HandlerType,
    bool IsPrimary,
    bool IsAlreadySubscribed,
    string SuggestedHandlerName
);

public sealed record CodeBehindTabOptionDto(
    string ControlName,
    string? TabTitleAttr,
    bool IsAlreadySetInCode,
    string SuggestedLocKey
);

public sealed record CodeBehindInspectRequest(
    string XamlRelativePath,
    string XamlContent
);

public sealed record CodeBehindInspectDto(
    string XamlRelativePath,
    string CsRelativePath,
    bool CsExists,
    bool HasSyntaxErrors,
    string? SyntaxError,
    string NamespaceName,
    string ClassName,
    string BaseTypeName,
    string? BaseTypeNamespace,
    bool HasGenerateTypedNameReferences,
    bool HasRobustXamlLoader,
    List<CodeBehindEventOptionDto> Events,
    List<CodeBehindTabOptionDto> Tabs
);

public sealed record CodeBehindEventBindingRequest(
    string ControlName,
    string EventName,
    string? HandlerName = null
);

public sealed record CodeBehindTabTitleRequest(
    string ControlName,
    string LocKey
);

public sealed record CodeBehindGenerateRequest(
    string XamlRelativePath,
    string XamlContent,
    string HandlerStyle,
    List<CodeBehindEventBindingRequest> Bindings,
    List<CodeBehindTabTitleRequest>? TabTitles = null,
    string? NamespaceOverride = null,
    string? ClassNameOverride = null
);

public sealed record CodeBehindPreviewDto(
    string CsRelativePath,
    bool FileExists,
    bool HasChanges,
    string OriginalContent,
    string GeneratedContent,
    List<string> AddedUsings,
    List<string> AddedSubscriptions,
    List<string> AddedMembers,
    List<string> SkippedDuplicates,
    List<string> Warnings
);

public sealed record CodeBehindApplyResultDto(
    string CsRelativePath,
    bool Created,
    string Content
);

using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SS14XamlEditor.Backend.Models;

namespace SS14XamlEditor.Backend.Services;

public sealed partial class CodeBehindGeneratorService(
    WorkspaceService workspace,
    ControlCatalogService catalogService,
    AppLogService logs)
{
    private const string XamlXNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private static readonly HashSet<string> PrimaryUiEvents = new(StringComparer.Ordinal)
    {
        "OnPressed",
        "OnToggled",
        "OnTextChanged",
        "OnTextEntered",
        "OnTabChanged",
        "OnItemSelected",
        "OnItemDeselected",
        "OnValueChanged",
        "OnClose",
        "OnOpen",
        "OnButtonDown",
        "OnButtonUp",
        "OnSelectedItemChanged"
    };

    private static readonly Dictionary<string, (string QualifiedType, string RequiredUsing)> NestedEventArgMap = new(StringComparer.Ordinal)
    {
        ["ButtonEventArgs"] = ("BaseButton.ButtonEventArgs", "Robust.Client.UserInterface.Controls"),
        ["ButtonToggledEventArgs"] = ("BaseButton.ButtonToggledEventArgs", "Robust.Client.UserInterface.Controls"),
        ["LineEditEventArgs"] = ("LineEdit.LineEditEventArgs", "Robust.Client.UserInterface.Controls"),
        ["LineEditTextRemovedEventArgs"] = ("LineEdit.LineEditTextRemovedEventArgs", "Robust.Client.UserInterface.Controls"),
        ["ItemListSelectedEventArgs"] = ("ItemList.ItemListSelectedEventArgs", "Robust.Client.UserInterface.Controls"),
        ["ItemListDeselectedEventArgs"] = ("ItemList.ItemListDeselectedEventArgs", "Robust.Client.UserInterface.Controls"),
        ["ItemListHoverEventArgs"] = ("ItemList.ItemListHoverEventArgs", "Robust.Client.UserInterface.Controls"),
        ["ItemSelectedEventArgs"] = ("OptionButton.ItemSelectedEventArgs", "Robust.Client.UserInterface.Controls"),
        ["ItemPressedEventArgs"] = ("MultiselectOptionButton.ItemPressedEventArgs", "Robust.Client.UserInterface.Controls"),
        ["FloatSpinBoxEventArgs"] = ("FloatSpinBox.FloatSpinBoxEventArgs", "Robust.Client.UserInterface.Controls"),
        ["Range"] = ("Robust.Client.UserInterface.Controls.Range", "Robust.Client.UserInterface.Controls"),
        ["Control"] = ("Control", "Robust.Client.UserInterface"),
        ["ControlChildMovedEventArgs"] = ("ControlChildMovedEventArgs", "Robust.Client.UserInterface"),
        ["GUIBoundKeyEventArgs"] = ("GUIBoundKeyEventArgs", "Robust.Client.UserInterface"),
        ["GUIMouseHoverEventArgs"] = ("GUIMouseHoverEventArgs", "Robust.Client.UserInterface"),
        ["GUITextEnteredEventArgs"] = ("GUITextEnteredEventArgs", "Robust.Client.UserInterface"),
    };

    private sealed record ParsedXamlNamedControl(
        string Name,
        string LocalTypeName,
        string? ClrNamespace,
        bool IsTabContainerChild,
        string? TabTitleAttr
    );

    private sealed record ParsedXamlSummary(
        string RootTypeName,
        string? RootClrNamespace,
        string? XClass,
        List<ParsedXamlNamedControl> NamedControls
    );

    private sealed record ResolvedEventSignature(
        string MethodParamList,
        string RelayEventType,
        string RelayLambdaExpr,
        List<string> RequiredUsings
    );

    private sealed record TextInsertion(int Position, int Order, string Text);

    [GeneratedRegex(@"([a-z0-9])([A-Z])")]
    private static partial Regex KebabRegex1();

    [GeneratedRegex(@"([A-Z]+)([A-Z][a-z])")]
    private static partial Regex KebabRegex2();

    [GeneratedRegex(@"[^A-Za-z0-9]+")]
    private static partial Regex KebabRegex3();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ValidIdentifierRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.]*$")]
    private static partial Regex ValidNamespaceRegex();

    public async Task<CodeBehindInspectDto> InspectAsync(
        CodeBehindInspectRequest request,
        CancellationToken cancellationToken)
    {
        var (xamlRel, csRel, csFullPath) = ResolvePaths(request.XamlRelativePath);
        var catalog = await catalogService.GetCatalogAsync(wait: true, cancellationToken);
        var xamlSummary = ParseXamlSummary(request.XamlContent);

        var (nsName, className) = DeriveNamespaceAndClass(xamlRel, xamlSummary.XClass);
        var rootInfo = FindControl(catalog, xamlSummary.RootTypeName, xamlSummary.RootClrNamespace);
        var baseTypeName = rootInfo?.Name ?? xamlSummary.RootTypeName;
        var baseTypeNs = rootInfo?.Namespace ?? xamlSummary.RootClrNamespace;

        var csExists = File.Exists(csFullPath);
        var hasSyntaxErrors = false;
        string? syntaxError = null;
        var hasGenerateAttr = false;
        var hasXamlLoader = false;
        var subscribedPairs = new HashSet<(string Control, string Event)>();
        var tabTitlesInCode = new HashSet<string>(StringComparer.Ordinal);

        if (csExists)
        {
            var csText = await File.ReadAllTextAsync(csFullPath, Encoding.UTF8, cancellationToken);
            var tree = CSharpSyntaxTree.ParseText(csText, cancellationToken: cancellationToken);
            var firstErr = tree.GetDiagnostics(cancellationToken)
                .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);

            if (firstErr != null)
            {
                hasSyntaxErrors = true;
                var lineSpan = firstErr.Location.GetLineSpan();
                syntaxError = $"L{lineSpan.StartLinePosition.Line + 1}: {firstErr.GetMessage()}";
            }

            var cu = tree.GetCompilationUnitRoot(cancellationToken);
            var cls = FindTargetClass(cu, className);
            if (cls != null)
            {
                className = cls.Identifier.Text;
                var existingNs = GetClassNamespace(cls);
                if (string.IsNullOrWhiteSpace(existingNs) == false)
                    nsName = existingNs;

                hasGenerateAttr = HasGenerateTypedNameReferences(cls);
                hasXamlLoader = HasRobustXamlLoaderCall(cls);
                CollectExistingSubscriptions(cls, subscribedPairs, tabTitlesInCode);
            }
        }

        var controlLookup = BuildCatalogLookup(catalog);
        var events = new List<CodeBehindEventOptionDto>();
        var tabs = new List<CodeBehindTabOptionDto>();
        var docLocPrefix = ToKebabCase(className);
        if (string.IsNullOrEmpty(docLocPrefix))
            docLocPrefix = "ui";

        foreach (var ctrl in xamlSummary.NamedControls)
        {
            if (ctrl.IsTabContainerChild)
            {
                var suggestedKey = $"{docLocPrefix}-{ToKebabCase(ctrl.Name)}";
                tabs.Add(new CodeBehindTabOptionDto(
                    ControlName: ctrl.Name,
                    TabTitleAttr: ctrl.TabTitleAttr,
                    IsAlreadySetInCode: tabTitlesInCode.Contains(ctrl.Name),
                    SuggestedLocKey: suggestedKey
                ));
            }

            var resolvedCtrl = FindControl(catalog, ctrl.LocalTypeName, ctrl.ClrNamespace);
            var allEvents = CollectInheritedEvents(resolvedCtrl, controlLookup);

            foreach (var ev in allEvents)
            {
                var isPrimary = PrimaryUiEvents.Contains(ev.Name);
                var isSub = subscribedPairs.Contains((ctrl.Name, ev.Name));
                var suggestedHandler = BuildSuggestedHandlerName(ctrl.Name, ev.Name);

                events.Add(new CodeBehindEventOptionDto(
                    ControlName: ctrl.Name,
                    ControlType: resolvedCtrl?.Name ?? ctrl.LocalTypeName,
                    EventName: ev.Name,
                    HandlerType: ev.HandlerType,
                    IsPrimary: isPrimary,
                    IsAlreadySubscribed: isSub,
                    SuggestedHandlerName: suggestedHandler
                ));
            }
        }

        events.Sort((a, b) =>
        {
            var cmpPrimary = b.IsPrimary.CompareTo(a.IsPrimary);
            if (cmpPrimary != 0) return cmpPrimary;
            var cmpCtrl = StringComparer.Ordinal.Compare(a.ControlName, b.ControlName);
            if (cmpCtrl != 0) return cmpCtrl;
            return StringComparer.Ordinal.Compare(a.EventName, b.EventName);
        });

        return new CodeBehindInspectDto(
            XamlRelativePath: xamlRel,
            CsRelativePath: csRel,
            CsExists: csExists,
            HasSyntaxErrors: hasSyntaxErrors,
            SyntaxError: syntaxError,
            NamespaceName: nsName,
            ClassName: className,
            BaseTypeName: baseTypeName,
            BaseTypeNamespace: baseTypeNs,
            HasGenerateTypedNameReferences: hasGenerateAttr,
            HasRobustXamlLoader: hasXamlLoader,
            Events: events,
            Tabs: tabs
        );
    }

    public async Task<CodeBehindPreviewDto> PreviewAsync(
        CodeBehindGenerateRequest request,
        CancellationToken cancellationToken)
    {
        var (xamlRel, csRel, csFullPath) = ResolvePaths(request.XamlRelativePath);
        var catalog = await catalogService.GetCatalogAsync(wait: true, cancellationToken);
        var controlLookup = BuildCatalogLookup(catalog);
        var xamlSummary = ParseXamlSummary(request.XamlContent);

        var (nsName, className) = DeriveNamespaceAndClass(xamlRel, xamlSummary.XClass);
        if (string.IsNullOrWhiteSpace(request.NamespaceOverride) == false)
        {
            var candidateNs = request.NamespaceOverride.Trim();
            if (ValidNamespaceRegex().IsMatch(candidateNs) == false)
                throw new ArgumentException($"Invalid namespace: '{candidateNs}'.");
            nsName = candidateNs;
        }
        if (string.IsNullOrWhiteSpace(request.ClassNameOverride) == false)
        {
            var candidateCls = request.ClassNameOverride.Trim();
            if (ValidIdentifierRegex().IsMatch(candidateCls) == false)
                throw new ArgumentException($"Invalid class name: '{candidateCls}'.");
            className = candidateCls;
        }

        var rootInfo = FindControl(catalog, xamlSummary.RootTypeName, xamlSummary.RootClrNamespace);
        var baseTypeName = rootInfo?.Name ?? xamlSummary.RootTypeName;
        var baseTypeNs = rootInfo?.Namespace ?? xamlSummary.RootClrNamespace;

        var handlerStyle = string.Equals(request.HandlerStyle, "event", StringComparison.OrdinalIgnoreCase)
            ? "event"
            : "method";

        // Карта доступных событий для выбранных контролов
        var namedControlsByName = new Dictionary<string, ParsedXamlNamedControl>(StringComparer.Ordinal);
        foreach (var c in xamlSummary.NamedControls)
            namedControlsByName.TryAdd(c.Name, c);

        var eventMetaLookup = new Dictionary<(string Control, string Event), ControlEventDto>();
        foreach (var binding in request.Bindings ?? [])
        {
            if (namedControlsByName.TryGetValue(binding.ControlName, out var ctrl) == false)
                continue;
            var resolvedCtrl = FindControl(catalog, ctrl.LocalTypeName, ctrl.ClrNamespace);
            var allEvents = CollectInheritedEvents(resolvedCtrl, controlLookup);
            var foundEv = allEvents.FirstOrDefault(e => e.Name == binding.EventName);
            if (foundEv != null)
                eventMetaLookup[(binding.ControlName, binding.EventName)] = foundEv;
        }

        var fileExists = File.Exists(csFullPath);

        if (fileExists == false)
        {
            return GenerateNewFilePreview(
                csRel,
                nsName,
                className,
                baseTypeName,
                baseTypeNs,
                handlerStyle,
                request.Bindings ?? [],
                request.TabTitles ?? [],
                eventMetaLookup
            );
        }

        var originalContent = await File.ReadAllTextAsync(csFullPath, Encoding.UTF8, cancellationToken);
        return PatchExistingFilePreview(
            csRel,
            originalContent,
            className,
            handlerStyle,
            request.Bindings ?? [],
            request.TabTitles ?? [],
            eventMetaLookup,
            cancellationToken
        );
    }

    public async Task<CodeBehindApplyResultDto> ApplyAsync(
        CodeBehindGenerateRequest request,
        CancellationToken cancellationToken)
    {
        var (_, csRel, csFullPath) = ResolvePaths(request.XamlRelativePath);
        var preview = await PreviewAsync(request, cancellationToken);

        // Финальная проверка синтаксиса Roslyn перед записью на диск
        var verifyTree = CSharpSyntaxTree.ParseText(preview.GeneratedContent, cancellationToken: cancellationToken);
        var syntaxErr = verifyTree.GetDiagnostics(cancellationToken)
            .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);

        if (syntaxErr != null)
        {
            var span = syntaxErr.Location.GetLineSpan();
            throw new InvalidOperationException(
                $"Generated C# contains syntax error at L{span.StartLinePosition.Line + 1}: {syntaxErr.GetMessage()}");
        }

        var dir = Path.GetDirectoryName(csFullPath);
        if (string.IsNullOrEmpty(dir) == false && Directory.Exists(dir) == false)
            Directory.CreateDirectory(dir);

        await File.WriteAllTextAsync(csFullPath, preview.GeneratedContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);

        var actionWord = preview.FileExists ? "Updated" : "Created";
        logs.Info("CodeBehind", $"{actionWord} {csRel} (+{preview.AddedSubscriptions.Count} bindings, +{preview.AddedMembers.Count} members)");

        return new CodeBehindApplyResultDto(
            CsRelativePath: csRel,
            Created: preview.FileExists == false,
            Content: preview.GeneratedContent
        );
    }

    // ==================== ГЕНЕРАЦИЯ НОВОГО .xaml.cs ====================

    private static CodeBehindPreviewDto GenerateNewFilePreview(
        string csRel,
        string nsName,
        string className,
        string baseTypeName,
        string? baseTypeNs,
        string handlerStyle,
        List<CodeBehindEventBindingRequest> bindings,
        List<CodeBehindTabTitleRequest> tabTitles,
        Dictionary<(string Control, string Event), ControlEventDto> eventMetaLookup)
    {
        const string nl = "\n";
        var requiredUsings = new HashSet<string>(StringComparer.Ordinal)
        {
            "Robust.Client.AutoGenerated",
            "Robust.Client.UserInterface.XAML"
        };

        if (string.IsNullOrWhiteSpace(baseTypeNs) == false && baseTypeNs != nsName)
            requiredUsings.Add(baseTypeNs);

        var addedSubscriptions = new List<string>();
        var addedMembers = new List<string>();
        var skippedDuplicates = new List<string>();
        var warnings = new List<string>();

        var seenPairs = new HashSet<(string, string)>();
        var usedMemberNames = new HashSet<string>(StringComparer.Ordinal);

        var ctorLines = new List<string>();
        var eventFieldDecls = new List<string>();
        var methodDecls = new List<string>();

        foreach (var b in bindings)
        {
            if (string.IsNullOrWhiteSpace(b.ControlName) || string.IsNullOrWhiteSpace(b.EventName))
                continue;

            if (seenPairs.Add((b.ControlName, b.EventName)) == false)
            {
                skippedDuplicates.Add($"{b.ControlName}.{b.EventName}");
                continue;
            }

            var rawHandlerType = eventMetaLookup.TryGetValue((b.ControlName, b.EventName), out var meta)
                ? meta.HandlerType
                : "Action?";

            var sig = ResolveEventSignature(rawHandlerType);
            if (handlerStyle == "method" || sig.RelayEventType.Contains('.'))
            {
                foreach (var u in sig.RequiredUsings)
                {
                    if (u != nsName) requiredUsings.Add(u);
                }
            }

            var memberName = SanitizeUniqueMemberName(
                string.IsNullOrWhiteSpace(b.HandlerName) ? BuildSuggestedHandlerName(b.ControlName, b.EventName) : b.HandlerName!,
                usedMemberNames);

            if (handlerStyle == "event")
            {
                requiredUsings.Add("System");
                var eventDecl = $"public event {sig.RelayEventType} {memberName};";
                var subLine = $"{b.ControlName}.{b.EventName} += {sig.RelayLambdaExpr.Replace("__EVENT__", memberName)};";
                eventFieldDecls.Add(eventDecl);
                ctorLines.Add(subLine);
                addedSubscriptions.Add($"{b.ControlName}.{b.EventName}");
                addedMembers.Add(memberName);
            }
            else
            {
                var subLine = $"{b.ControlName}.{b.EventName} += {memberName};";
                var methodBody =
                    $"    private void {memberName}({sig.MethodParamList}){nl}" +
                    $"    {{{nl}" +
                    $"        // TODO: handle {b.ControlName}.{b.EventName}{nl}" +
                    $"    }}";
                ctorLines.Add(subLine);
                methodDecls.Add(methodBody);
                addedSubscriptions.Add($"{b.ControlName}.{b.EventName}");
                addedMembers.Add(memberName);
            }
        }

        var seenTabs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tab in tabTitles)
        {
            if (string.IsNullOrWhiteSpace(tab.ControlName) || string.IsNullOrWhiteSpace(tab.LocKey))
                continue;
            if (seenTabs.Add(tab.ControlName) == false)
                continue;

            requiredUsings.Add("Robust.Client.UserInterface.Controls");
            requiredUsings.Add("Robust.Shared.Localization");
            var safeKey = tab.LocKey.Trim().Replace("\"", "");
            var line = $"TabContainer.SetTabTitle({tab.ControlName}, Loc.GetString(\"{safeKey}\"));";
            ctorLines.Add(line);
            addedSubscriptions.Add($"TabTitle:{tab.ControlName}");
        }

        var sortedUsings = SortUsings(requiredUsings);

        var sb = new StringBuilder();
        foreach (var u in sortedUsings)
            sb.Append("using ").Append(u).Append(';').Append(nl);

        sb.Append(nl);
        sb.Append("namespace ").Append(nsName).Append(';').Append(nl);
        sb.Append(nl);
        sb.Append("[GenerateTypedNameReferences]").Append(nl);
        sb.Append("public sealed partial class ").Append(className).Append(" : ").Append(baseTypeName).Append(nl);
        sb.Append('{').Append(nl);

        if (eventFieldDecls.Count > 0)
        {
            foreach (var evDecl in eventFieldDecls)
                sb.Append("    ").Append(evDecl).Append(nl);
            sb.Append(nl);
        }

        sb.Append("    public ").Append(className).Append("()").Append(nl);
        sb.Append("    {").Append(nl);
        sb.Append("        RobustXamlLoader.Load(this);").Append(nl);

        if (ctorLines.Count > 0)
        {
            sb.Append(nl);
            foreach (var line in ctorLines)
                sb.Append("        ").Append(line).Append(nl);
        }

        sb.Append("    }").Append(nl);

        if (methodDecls.Count > 0)
        {
            foreach (var m in methodDecls)
            {
                sb.Append(nl).Append(m).Append(nl);
            }
        }

        sb.Append('}').Append(nl);

        return new CodeBehindPreviewDto(
            CsRelativePath: csRel,
            FileExists: false,
            HasChanges: true,
            OriginalContent: string.Empty,
            GeneratedContent: sb.ToString(),
            AddedUsings: sortedUsings,
            AddedSubscriptions: addedSubscriptions,
            AddedMembers: addedMembers,
            SkippedDuplicates: skippedDuplicates,
            Warnings: warnings
        );
    }

    // ==================== БЕЗОПАСНЫЙ ПАТЧ СУЩЕСТВУЮЩЕГО .xaml.cs ====================

    private static CodeBehindPreviewDto PatchExistingFilePreview(
        string csRel,
        string originalContent,
        string expectedClassName,
        string handlerStyle,
        List<CodeBehindEventBindingRequest> bindings,
        List<CodeBehindTabTitleRequest> tabTitles,
        Dictionary<(string Control, string Event), ControlEventDto> eventMetaLookup,
        CancellationToken cancellationToken)
    {
        var nl = originalContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var tree = CSharpSyntaxTree.ParseText(originalContent, cancellationToken: cancellationToken);
        var firstErr = tree.GetDiagnostics(cancellationToken)
            .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);

        if (firstErr != null)
        {
            var span = firstErr.Location.GetLineSpan();
            throw new InvalidOperationException(
                $"Existing .xaml.cs has syntax error at L{span.StartLinePosition.Line + 1}: {firstErr.GetMessage()}. Fix it before patching.");
        }

        var cu = tree.GetCompilationUnitRoot(cancellationToken);
        var cls = FindTargetClass(cu, expectedClassName)
            ?? throw new InvalidOperationException($"No class declaration found in {csRel}.");

        var existingNs = GetClassNamespace(cls);
        var existingUsings = cu.Usings
            .Where(u => u.Name != null && u.Alias == null && u.StaticKeyword.IsKind(SyntaxKind.None))
            .Select(u => u.Name!.ToString())
            .ToHashSet(StringComparer.Ordinal);

        var existingSubscriptions = new HashSet<(string Control, string Event)>();
        var existingTabTitles = new HashSet<string>(StringComparer.Ordinal);
        CollectExistingSubscriptions(cls, existingSubscriptions, existingTabTitles);

        var existingMemberNames = CollectExistingMemberNames(cls);

        var requiredUsings = new HashSet<string>(StringComparer.Ordinal);
        var addedSubscriptions = new List<string>();
        var addedMembers = new List<string>();
        var skippedDuplicates = new List<string>();
        var warnings = new List<string>();

        var newCtorStatements = new List<string>();
        var newEventFieldDecls = new List<string>();
        var newMethodDecls = new List<string>();

        var classIndent = GetLineIndent(originalContent, cls.SpanStart);
        var memberIndent = DetectMemberIndent(originalContent, cls, classIndent);

        foreach (var b in bindings)
        {
            if (string.IsNullOrWhiteSpace(b.ControlName) || string.IsNullOrWhiteSpace(b.EventName))
                continue;

            // Жесткая защита от дублирования подписок в СС14
            if (existingSubscriptions.Add((b.ControlName, b.EventName)) == false)
            {
                skippedDuplicates.Add($"{b.ControlName}.{b.EventName}");
                continue;
            }

            var rawHandlerType = eventMetaLookup.TryGetValue((b.ControlName, b.EventName), out var meta)
                ? meta.HandlerType
                : "Action?";

            var sig = ResolveEventSignature(rawHandlerType);
            if (handlerStyle == "method" || sig.RelayEventType.Contains('.'))
            {
                foreach (var u in sig.RequiredUsings)
                {
                    if (u != existingNs && existingUsings.Contains(u) == false)
                        requiredUsings.Add(u);
                }
            }

            var memberName = SanitizeUniqueMemberName(
                string.IsNullOrWhiteSpace(b.HandlerName) ? BuildSuggestedHandlerName(b.ControlName, b.EventName) : b.HandlerName!,
                existingMemberNames);

            if (handlerStyle == "event")
            {
                if (existingUsings.Contains("System") == false)
                    requiredUsings.Add("System");

                newEventFieldDecls.Add($"{memberIndent}public event {sig.RelayEventType} {memberName};");
                newCtorStatements.Add($"{b.ControlName}.{b.EventName} += {sig.RelayLambdaExpr.Replace("__EVENT__", memberName)};");
                addedSubscriptions.Add($"{b.ControlName}.{b.EventName}");
                addedMembers.Add(memberName);
            }
            else
            {
                newCtorStatements.Add($"{b.ControlName}.{b.EventName} += {memberName};");
                newMethodDecls.Add(
                    $"{memberIndent}private void {memberName}({sig.MethodParamList}){nl}" +
                    $"{memberIndent}{{{nl}" +
                    $"{memberIndent}    // TODO: handle {b.ControlName}.{b.EventName}{nl}" +
                    $"{memberIndent}}}");
                addedSubscriptions.Add($"{b.ControlName}.{b.EventName}");
                addedMembers.Add(memberName);
            }
        }

        foreach (var tab in tabTitles)
        {
            if (string.IsNullOrWhiteSpace(tab.ControlName) || string.IsNullOrWhiteSpace(tab.LocKey))
                continue;

            if (existingTabTitles.Add(tab.ControlName) == false)
            {
                skippedDuplicates.Add($"TabTitle:{tab.ControlName}");
                continue;
            }

            if (existingUsings.Contains("Robust.Client.UserInterface.Controls") == false)
                requiredUsings.Add("Robust.Client.UserInterface.Controls");
            if (existingUsings.Contains("Robust.Shared.Localization") == false)
                requiredUsings.Add("Robust.Shared.Localization");

            var safeKey = tab.LocKey.Trim().Replace("\"", "");
            newCtorStatements.Add($"TabContainer.SetTabTitle({tab.ControlName}, Loc.GetString(\"{safeKey}\"));");
            addedSubscriptions.Add($"TabTitle:{tab.ControlName}");
        }

        var insertions = new List<TextInsertion>();
        var orderCounter = 0;

        // 1. Добавляем отсутствующий [GenerateTypedNameReferences]
        var needGenerateAttr = HasGenerateTypedNameReferences(cls) == false && (newCtorStatements.Count > 0);
        if (needGenerateAttr)
        {
            if (existingUsings.Contains("Robust.Client.AutoGenerated") == false)
                requiredUsings.Add("Robust.Client.AutoGenerated");

            var attrPos = GetLineStart(originalContent, cls.SpanStart);
            insertions.Add(new TextInsertion(attrPos, orderCounter++, $"{classIndent}[GenerateTypedNameReferences]{nl}"));
        }

        var ctor = cls.Members
            .OfType<ConstructorDeclarationSyntax>()
            .FirstOrDefault(c => c.Modifiers.Any(SyntaxKind.StaticKeyword) == false && c.ParameterList.Parameters.Count == 0);

        if (newCtorStatements.Count > 0 && ctor?.Body == null &&
            existingUsings.Contains("Robust.Client.UserInterface.XAML") == false)
        {
            requiredUsings.Add("Robust.Client.UserInterface.XAML");
        }

        // 2. Вставка отсутствующих using
        var addedUsings = SortUsings(requiredUsings);
        if (addedUsings.Count > 0)
        {
            var usingBlock = string.Join(nl, addedUsings.Select(u => $"using {u};")) + nl;
            if (cu.Usings.Count > 0)
            {
                var lastUsing = cu.Usings.Last();
                var insertPos = GetLineEndAfterNewline(originalContent, lastUsing.Span.End);
                var needsLeadingNl = insertPos == lastUsing.Span.End;
                insertions.Add(new TextInsertion(insertPos, orderCounter++, (needsLeadingNl ? nl : "") + usingBlock));
            }
            else
            {
                insertions.Add(new TextInsertion(0, orderCounter++, usingBlock + nl));
            }
        }

        // 3. Вставка подписок в конструктор (или создание конструктора, если его нет)
        if (newCtorStatements.Count > 0)
        {
            if (ctor?.Body != null)
            {
                if (HasRobustXamlLoaderCall(cls) == false)
                    warnings.Add("Constructor does not contain RobustXamlLoader.Load(this); verify XAML loading.");

                var stmtIndent = DetectStatementIndent(originalContent, ctor.Body, memberIndent + "    ");
                var anchorStmt = FindBestCtorAnchor(ctor.Body);

                if (anchorStmt != null)
                {
                    var insertPos = GetLineEndAfterNewline(originalContent, anchorStmt.Span.End);
                    var needsLeadingNl = insertPos == anchorStmt.Span.End;
                    var block = (needsLeadingNl ? nl : "") +
                                string.Join(nl, newCtorStatements.Select(s => $"{stmtIndent}{s}")) + nl;
                    insertions.Add(new TextInsertion(insertPos, orderCounter++, block));
                }
                else
                {
                    var closeBraceLineStart = GetLineStart(originalContent, ctor.Body.CloseBraceToken.SpanStart);
                    var block = string.Join(nl, newCtorStatements.Select(s => $"{stmtIndent}{s}")) + nl;
                    insertions.Add(new TextInsertion(closeBraceLineStart, orderCounter++, block));
                }
            }
            else
            {

                var stmtIndent = memberIndent + "    ";
                var ctorText =
                    $"{nl}{memberIndent}public {cls.Identifier.Text}(){nl}" +
                    $"{memberIndent}{{{nl}" +
                    $"{stmtIndent}RobustXamlLoader.Load(this);{nl}{nl}" +
                    string.Join(nl, newCtorStatements.Select(s => $"{stmtIndent}{s}")) + nl +
                    $"{memberIndent}}}{nl}";

                var openBraceEnd = GetLineEndAfterNewline(originalContent, cls.OpenBraceToken.Span.End);
                insertions.Add(new TextInsertion(openBraceEnd, orderCounter++, ctorText));
            }
        }

        // 4. Вставка публичных event-полей (для стиля "event")
        if (newEventFieldDecls.Count > 0)
        {
            var block = string.Join(nl, newEventFieldDecls) + nl;
            var lastEvent = cls.Members.OfType<EventFieldDeclarationSyntax>().LastOrDefault();
            if (lastEvent != null)
            {
                var pos = GetLineEndAfterNewline(originalContent, lastEvent.Span.End);
                insertions.Add(new TextInsertion(pos, orderCounter++, block));
            }
            else if (ctor != null)
            {
                var pos = GetLineStart(originalContent, ctor.SpanStart);
                insertions.Add(new TextInsertion(pos, orderCounter++, block + nl));
            }
            else
            {
                var pos = GetLineEndAfterNewline(originalContent, cls.OpenBraceToken.Span.End);
                insertions.Add(new TextInsertion(pos, orderCounter++, block + nl));
            }
        }

        // 5. Вставка новых private-методов в конец класса перед '}'
        if (newMethodDecls.Count > 0)
        {
            var closeBraceLineStart = GetLineStart(originalContent, cls.CloseBraceToken.SpanStart);
            var block = nl + string.Join(nl + nl, newMethodDecls) + nl;
            insertions.Add(new TextInsertion(closeBraceLineStart, orderCounter++, block));
        }

        var generatedContent = ApplyInsertions(originalContent, insertions);

        // Самопроверка сгенерированного файла через Roslyn
        var verifyTree = CSharpSyntaxTree.ParseText(generatedContent, cancellationToken: cancellationToken);
        var verifyErr = verifyTree.GetDiagnostics(cancellationToken)
            .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        if (verifyErr != null)
        {
            var span = verifyErr.Location.GetLineSpan();
            warnings.Add($"Roslyn syntax check warning at L{span.StartLinePosition.Line + 1}: {verifyErr.GetMessage()}");
        }

        return new CodeBehindPreviewDto(
            CsRelativePath: csRel,
            FileExists: true,
            HasChanges: generatedContent != originalContent,
            OriginalContent: originalContent,
            GeneratedContent: generatedContent,
            AddedUsings: addedUsings,
            AddedSubscriptions: addedSubscriptions,
            AddedMembers: addedMembers,
            SkippedDuplicates: skippedDuplicates,
            Warnings: warnings
        );
    }

    // ==================== ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ ====================

    private (string XamlRel, string CsRel, string CsFullPath) ResolvePaths(string rawXamlRelativePath)
    {
        var current = workspace.GetCurrentWorkspace()
            ?? throw new InvalidOperationException("Workspace is not opened.");

        var cleanRel = rawXamlRelativePath.Trim().Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(cleanRel) || cleanRel.Contains("..") ||
            cleanRel.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) == false)
        {
            throw new ArgumentException("Valid .xaml relative path is required.");
        }

        var csRel = cleanRel + ".cs";
        var fullRoot = Path.GetFullPath(current.RootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootWithSep = fullRoot + Path.DirectorySeparatorChar;
        var csFull = Path.GetFullPath(Path.Combine(fullRoot, csRel.Replace('/', Path.DirectorySeparatorChar)));

        if (csFull.StartsWith(rootWithSep, PathComparison) == false)
            throw new ArgumentException("Target path escapes workspace root.");

        return (cleanRel, csRel, csFull);
    }

    private static ParsedXamlSummary ParseXamlSummary(string xamlContent)
    {
        if (string.IsNullOrWhiteSpace(xamlContent))
            throw new ArgumentException("XAML content is empty.");

        XDocument doc;
        try
        {
            doc = XDocument.Parse(xamlContent, LoadOptions.None);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Cannot parse XAML: {ex.Message}");
        }

        var root = doc.Root ?? throw new InvalidOperationException("XAML has no root element.");
        var xClass = root.Attribute(XName.Get("Class", XamlXNamespace))?.Value
                     ?? root.Attributes().FirstOrDefault(a => a.Name.LocalName == "Class")?.Value;

        var rootClrNs = ExtractClrNamespace(root.Name.NamespaceName);
        var namedControls = new List<ParsedXamlNamedControl>();

        void Walk(XElement el, string? parentLocalName)
        {
            var local = el.Name.LocalName;
            if (local.Contains('.'))
                return;

            var nameAttr = el.Attribute("Name")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(nameAttr) == false && ValidIdentifierRegex().IsMatch(nameAttr))
            {
                var tabTitleAttr = el.Attributes()
                    .FirstOrDefault(a => a.Name.LocalName.Equals("TabContainer.TabTitle", StringComparison.Ordinal))
                    ?.Value;

                namedControls.Add(new ParsedXamlNamedControl(
                    Name: nameAttr,
                    LocalTypeName: local,
                    ClrNamespace: ExtractClrNamespace(el.Name.NamespaceName),
                    IsTabContainerChild: string.Equals(parentLocalName, "TabContainer", StringComparison.Ordinal),
                    TabTitleAttr: tabTitleAttr
                ));
            }

            foreach (var child in el.Elements())
                Walk(child, local);
        }

        foreach (var child in root.Elements())
            Walk(child, root.Name.LocalName);

        return new ParsedXamlSummary(
            RootTypeName: root.Name.LocalName,
            RootClrNamespace: rootClrNs,
            XClass: xClass,
            NamedControls: namedControls
        );
    }

    private static string? ExtractClrNamespace(string xmlNamespaceUri)
    {
        if (string.IsNullOrWhiteSpace(xmlNamespaceUri) ||
            xmlNamespaceUri.StartsWith("clr-namespace:", StringComparison.Ordinal) == false)
        {
            return null;
        }

        var rest = xmlNamespaceUri["clr-namespace:".Length..];
        var semi = rest.IndexOf(';');
        var ns = (semi >= 0 ? rest[..semi] : rest).Trim();
        return string.IsNullOrEmpty(ns) ? null : ns;
    }

    private static (string NamespaceName, string ClassName) DeriveNamespaceAndClass(string xamlRel, string? xClass)
    {
        if (string.IsNullOrWhiteSpace(xClass) == false)
        {
            var trimmed = xClass.Trim();
            var lastDot = trimmed.LastIndexOf('.');
            if (lastDot > 0 && lastDot < trimmed.Length - 1)
                return (trimmed[..lastDot], trimmed[(lastDot + 1)..]);
        }

        var fileName = Path.GetFileName(xamlRel);
        var stem = fileName.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^5]
            : Path.GetFileNameWithoutExtension(fileName);

        var dir = Path.GetDirectoryName(xamlRel.Replace('/', Path.DirectorySeparatorChar)) ?? string.Empty;
        var rawSegments = dir.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/'], StringSplitOptions.RemoveEmptyEntries);

        // В SS14 корни вроде RobustToolbox/Robust.Client/... начинают namespace с Robust.Client
        var startIdx = 0;
        if (rawSegments.Length >= 2 && rawSegments[0].Equals("RobustToolbox", StringComparison.OrdinalIgnoreCase))
            startIdx = 1;

        var nsSegments = rawSegments.Skip(startIdx)
            .Select(s => s.Replace('-', '_').Replace(' ', '_'))
            .Where(s => string.IsNullOrWhiteSpace(s) == false)
            .ToArray();

        var ns = nsSegments.Length > 0 ? string.Join('.', nsSegments) : "Content.Client.UserInterface";
        return (ns, stem);
    }

    private static Dictionary<string, ControlInfoDto> BuildCatalogLookup(ControlCatalogDto catalog)
    {
        var dict = new Dictionary<string, ControlInfoDto>(StringComparer.Ordinal);
        foreach (var c in catalog.Controls)
            dict[c.FullName] = c;
        return dict;
    }

    private static ControlInfoDto? FindControl(ControlCatalogDto catalog, string shortName, string? clrNs)
    {
        if (string.IsNullOrWhiteSpace(clrNs) == false)
        {
            var exact = catalog.Controls.FirstOrDefault(c =>
                c.Name == shortName && c.Namespace == clrNs);
            if (exact != null) return exact;
        }

        var defaultSet = new HashSet<string>(catalog.DefaultXmlnsNamespaces, StringComparer.Ordinal);
        var inDefault = catalog.Controls.FirstOrDefault(c =>
            c.Name == shortName && defaultSet.Contains(c.Namespace));
        if (inDefault != null) return inDefault;

        return catalog.Controls.FirstOrDefault(c => c.Name == shortName);
    }

    private static List<ControlEventDto> CollectInheritedEvents(
        ControlInfoDto? ctrl,
        Dictionary<string, ControlInfoDto> byFullName)
    {
        var map = new Dictionary<string, ControlEventDto>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var curr = ctrl;

        while (curr != null && visiting.Add(curr.FullName))
        {
            foreach (var ev in curr.Events)
                map.TryAdd(ev.Name, ev);

            if (string.IsNullOrWhiteSpace(curr.BaseType) ||
                byFullName.TryGetValue(curr.BaseType, out curr) == false)
            {
                break;
            }
        }

        return map.Values.ToList();
    }

    private static ResolvedEventSignature ResolveEventSignature(string rawHandlerType)
    {
        var clean = rawHandlerType.Trim().TrimEnd('?');
        var usings = new List<string>();

        if (clean == "Action" || clean == "System.Action")
        {
            return new ResolvedEventSignature(
                MethodParamList: string.Empty,
                RelayEventType: "Action?",
                RelayLambdaExpr: "() => __EVENT__?.Invoke()",
                RequiredUsings: usings
            );
        }

        if (clean == "EventHandler" || clean == "System.EventHandler")
        {
            usings.Add("System");
            return new ResolvedEventSignature(
                MethodParamList: "object? sender, EventArgs args",
                RelayEventType: "Action?",
                RelayLambdaExpr: "(_, _) => __EVENT__?.Invoke()",
                RequiredUsings: usings
            );
        }

        if (clean.StartsWith("EventHandler<", StringComparison.Ordinal) && clean.EndsWith('>'))
        {
            var inner = clean["EventHandler<".Length..^1].Trim();
            var (qual, reqUsing) = QualifyEventArgType(inner);
            if (reqUsing != null) usings.Add(reqUsing);
            return new ResolvedEventSignature(
                MethodParamList: $"object? sender, {qual} args",
                RelayEventType: $"Action<{qual}>?",
                RelayLambdaExpr: "(_, args) => __EVENT__?.Invoke(args)",
                RequiredUsings: usings
            );
        }

        if (clean.StartsWith("Action<", StringComparison.Ordinal) && clean.EndsWith('>'))
        {
            var inner = clean["Action<".Length..^1].Trim();
            var rawTypes = SplitTopLevelGenericArgs(inner);
            var qualifiedTypes = new List<string>(rawTypes.Count);

            foreach (var t in rawTypes)
            {
                var (qual, reqUsing) = QualifyEventArgType(t);
                qualifiedTypes.Add(qual);
                if (reqUsing != null) usings.Add(reqUsing);
            }

            if (qualifiedTypes.Count == 1)
            {
                var t0 = qualifiedTypes[0];
                var paramName = SuggestParamName(t0);

                // Эргономичный проброс для самых частых SS14-событий в BUI-окнах
                if (t0 == "BaseButton.ButtonEventArgs")
                {
                    return new ResolvedEventSignature(
                        MethodParamList: $"{t0} args",
                        RelayEventType: "Action?",
                        RelayLambdaExpr: "_ => __EVENT__?.Invoke()",
                        RequiredUsings: usings
                    );
                }

                if (t0 == "BaseButton.ButtonToggledEventArgs")
                {
                    return new ResolvedEventSignature(
                        MethodParamList: $"{t0} args",
                        RelayEventType: "Action<bool>?",
                        RelayLambdaExpr: "args => __EVENT__?.Invoke(args.Pressed)",
                        RequiredUsings: usings
                    );
                }

                if (t0 == "LineEdit.LineEditEventArgs")
                {
                    return new ResolvedEventSignature(
                        MethodParamList: $"{t0} args",
                        RelayEventType: "Action<string>?",
                        RelayLambdaExpr: "args => __EVENT__?.Invoke(args.Text)",
                        RequiredUsings: usings
                    );
                }

                return new ResolvedEventSignature(
                    MethodParamList: $"{t0} {paramName}",
                    RelayEventType: $"Action<{t0}>?",
                    RelayLambdaExpr: $"{paramName} => __EVENT__?.Invoke({paramName})",
                    RequiredUsings: usings
                );
            }

            var paramParts = new List<string>(qualifiedTypes.Count);
            var argNames = new List<string>(qualifiedTypes.Count);
            for (var i = 0; i < qualifiedTypes.Count; i++)
            {
                var aName = $"arg{i + 1}";
                argNames.Add(aName);
                paramParts.Add($"{qualifiedTypes[i]} {aName}");
            }

            return new ResolvedEventSignature(
                MethodParamList: string.Join(", ", paramParts),
                RelayEventType: $"Action<{string.Join(", ", qualifiedTypes)}>?",
                RelayLambdaExpr: $"({string.Join(", ", argNames)}) => __EVENT__?.Invoke({string.Join(", ", argNames)})",
                RequiredUsings: usings
            );
        }

        // Нестандартный делегат — генерируем безопасный пустой вариант
        return new ResolvedEventSignature(
            MethodParamList: string.Empty,
            RelayEventType: "Action?",
            RelayLambdaExpr: "() => __EVENT__?.Invoke()",
            RequiredUsings: usings
        );
    }

    private static (string QualifiedType, string? RequiredUsing) QualifyEventArgType(string rawType)
    {
        var trimmed = rawType.Trim();
        var isNullable = trimmed.EndsWith('?');
        var core = isNullable ? trimmed[..^1].Trim() : trimmed;

        if (NestedEventArgMap.TryGetValue(core, out var mapped))
        {
            var suffix = isNullable ? "?" : "";
            return (mapped.QualifiedType + suffix, mapped.RequiredUsing);
        }

        if (core.StartsWith("BaseButton.", StringComparison.Ordinal) ||
            core.StartsWith("LineEdit.", StringComparison.Ordinal) ||
            core.StartsWith("ItemList.", StringComparison.Ordinal) ||
            core.StartsWith("OptionButton.", StringComparison.Ordinal))
        {
            return (trimmed, "Robust.Client.UserInterface.Controls");
        }

        return (trimmed, null);
    }

    private static List<string> SplitTopLevelGenericArgs(string input)
    {
        var result = new List<string>();
        var depth = 0;
        var parenDepth = 0;
        var start = 0;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == '(') parenDepth++;
            else if (ch == ')') parenDepth--;
            else if (ch == ',' && depth == 0 && parenDepth == 0)
            {
                result.Add(input[start..i].Trim());
                start = i + 1;
            }
        }

        if (start < input.Length)
            result.Add(input[start..].Trim());

        return result;
    }

    private static string SuggestParamName(string typeName) => typeName switch
    {
        "int" or "Int32" => "index",
        "float" or "double" => "value",
        "bool" => "pressed",
        "string" or "string?" => "text",
        _ => "args"
    };

    private static ClassDeclarationSyntax? FindTargetClass(CompilationUnitSyntax cu, string expectedClassName)
    {
        var classes = cu.DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();
        return classes.FirstOrDefault(c => c.Identifier.Text == expectedClassName) ?? classes.FirstOrDefault();
    }

    private static string GetClassNamespace(ClassDeclarationSyntax cls)
    {
        var parts = cls.Ancestors()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Select(n => n.Name.ToString())
            .Reverse();
        return string.Join('.', parts);
    }

    private static bool HasGenerateTypedNameReferences(ClassDeclarationSyntax cls)
    {
        foreach (var list in cls.AttributeLists)
        {
            foreach (var attr in list.Attributes)
            {
                var name = attr.Name.ToString();
                if (name.EndsWith("GenerateTypedNameReferences", StringComparison.Ordinal) ||
                    name.EndsWith("GenerateTypedNameReferencesAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool HasRobustXamlLoaderCall(ClassDeclarationSyntax cls)
    {
        foreach (var inv in cls.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (inv.Expression is MemberAccessExpressionSyntax ma &&
                ma.Name.Identifier.Text == "Load" &&
                ma.Expression.ToString().EndsWith("RobustXamlLoader", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static void CollectExistingSubscriptions(
        ClassDeclarationSyntax cls,
        HashSet<(string Control, string Event)> subscribedPairs,
        HashSet<string> tabTitles)
    {
        foreach (var assign in cls.DescendantNodes().OfType<AssignmentExpressionSyntax>())
        {
            if (assign.IsKind(SyntaxKind.AddAssignmentExpression) == false)
                continue;

            if (assign.Left is MemberAccessExpressionSyntax ma)
            {
                var evName = ma.Name.Identifier.Text;
                string? ctrlName = ma.Expression switch
                {
                    IdentifierNameSyntax id => id.Identifier.Text,
                    MemberAccessExpressionSyntax inner when inner.Expression is ThisExpressionSyntax => inner.Name.Identifier.Text,
                    _ => null
                };

                if (string.IsNullOrWhiteSpace(ctrlName) == false)
                    subscribedPairs.Add((ctrlName, evName));
            }
        }

        foreach (var inv in cls.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (inv.Expression is MemberAccessExpressionSyntax ma &&
                ma.Name.Identifier.Text == "SetTabTitle" &&
                inv.ArgumentList.Arguments.Count >= 2 &&
                inv.ArgumentList.Arguments[0].Expression is IdentifierNameSyntax tabId)
            {
                tabTitles.Add(tabId.Identifier.Text);
            }
        }
    }

    private static HashSet<string> CollectExistingMemberNames(ClassDeclarationSyntax cls)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in cls.Members)
        {
            switch (member)
            {
                case MethodDeclarationSyntax m:
                    names.Add(m.Identifier.Text);
                    break;
                case PropertyDeclarationSyntax p:
                    names.Add(p.Identifier.Text);
                    break;
                case EventDeclarationSyntax e:
                    names.Add(e.Identifier.Text);
                    break;
                case EventFieldDeclarationSyntax ef:
                    foreach (var v in ef.Declaration.Variables)
                        names.Add(v.Identifier.Text);
                    break;
                case FieldDeclarationSyntax f:
                    foreach (var v in f.Declaration.Variables)
                        names.Add(v.Identifier.Text);
                    break;
            }
        }
        return names;
    }

    private static StatementSyntax? FindBestCtorAnchor(BlockSyntax body)
    {
        StatementSyntax? lastSubOrTab = null;
        StatementSyntax? xamlLoadStmt = null;

        foreach (var stmt in body.Statements)
        {
            var txt = stmt.ToString();
            if (txt.Contains("RobustXamlLoader.Load", StringComparison.Ordinal))
                xamlLoadStmt = stmt;

            if (stmt is ExpressionStatementSyntax exprStmt)
            {
                if (exprStmt.Expression.IsKind(SyntaxKind.AddAssignmentExpression) ||
                    txt.Contains("TabContainer.SetTabTitle", StringComparison.Ordinal))
                {
                    lastSubOrTab = stmt;
                }
            }
        }

        return lastSubOrTab ?? xamlLoadStmt ?? body.Statements.LastOrDefault();
    }

    private static string BuildSuggestedHandlerName(string controlName, string eventName)
    {
        var evSuffix = eventName.StartsWith("On", StringComparison.Ordinal) && eventName.Length > 2
            ? eventName[2..]
            : eventName;
        return $"On{controlName}{evSuffix}";
    }

    private static string SanitizeUniqueMemberName(string candidate, HashSet<string> usedNames)
    {
        var cleaned = Regex.Replace(candidate.Trim(), @"[^A-Za-z0-9_]", "");
        if (string.IsNullOrEmpty(cleaned) || char.IsDigit(cleaned[0]))
            cleaned = "OnControlEvent";

        var finalName = cleaned;
        var suffix = 2;
        while (usedNames.Add(finalName) == false)
            finalName = $"{cleaned}{suffix++}";

        return finalName;
    }

    private static List<string> SortUsings(IEnumerable<string> usings)
    {
        return usings
            .Where(u => string.IsNullOrWhiteSpace(u) == false)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(u => u == "System" || u.StartsWith("System.", StringComparison.Ordinal) ? 0
                        : u.StartsWith("Robust.", StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(u => u, StringComparer.Ordinal)
            .ToList();
    }

    private static string ApplyInsertions(string source, List<TextInsertion> insertions)
    {
        if (insertions.Count == 0)
            return source;

        // Применяем вставки справа налево; при одинаковой позиции сохраняем логический порядок Order
        var ordered = insertions
            .OrderByDescending(i => i.Position)
            .ThenByDescending(i => i.Order)
            .ToList();

        var sb = new StringBuilder(source);
        foreach (var ins in ordered)
        {
            var pos = Math.Clamp(ins.Position, 0, sb.Length);
            sb.Insert(pos, ins.Text);
        }
        return sb.ToString();
    }

    private static int GetLineStart(string text, int offset)
    {
        if (offset <= 0) return 0;
        var idx = text.LastIndexOf('\n', Math.Min(offset - 1, text.Length - 1));
        return idx >= 0 ? idx + 1 : 0;
    }

    private static int GetLineEndAfterNewline(string text, int offset)
    {
        var pos = Math.Clamp(offset, 0, text.Length);
        while (pos < text.Length && text[pos] != '\n' && text[pos] != '\r')
            pos++;
        if (pos < text.Length && text[pos] == '\r') pos++;
        if (pos < text.Length && text[pos] == '\n') pos++;
        return pos;
    }

    private static string GetLineIndent(string text, int offset)
    {
        var start = GetLineStart(text, offset);
        var pos = start;
        while (pos < text.Length && (text[pos] == ' ' || text[pos] == '\t'))
            pos++;
        return text[start..pos];
    }

    private static string DetectMemberIndent(string text, ClassDeclarationSyntax cls, string classIndent)
    {
        var firstMember = cls.Members.FirstOrDefault();
        if (firstMember != null)
        {
            var ind = GetLineIndent(text, firstMember.SpanStart);
            if (ind.Length > classIndent.Length)
                return ind;
        }
        return classIndent + "    ";
    }

    private static string DetectStatementIndent(string text, BlockSyntax body, string fallbackIndent)
    {
        var firstStmt = body.Statements.FirstOrDefault();
        if (firstStmt != null)
        {
            var ind = GetLineIndent(text, firstStmt.SpanStart);
            if (ind.Length > 0)
                return ind;
        }
        return fallbackIndent;
    }

    private static string ToKebabCase(string input)
    {
        var s = KebabRegex1().Replace(input, "$1-$2");
        s = KebabRegex2().Replace(s, "$1-$2");
        s = KebabRegex3().Replace(s, "-").Trim('-');
        return s.ToLowerInvariant();
    }
}

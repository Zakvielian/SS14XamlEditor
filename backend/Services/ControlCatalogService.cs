using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SS14XamlEditor.Backend.Models;

namespace SS14XamlEditor.Backend.Services;

public sealed class ControlCatalogService(AppLogService logs) : IDisposable
{
    private const string DefaultXmlnsUri = "https://spacestation14.io";
    private const string ControlFullName = "Robust.Client.UserInterface.Control";

    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".vscode", ".idea", "bin", "obj", "node_modules", "release", "Resources"
    };

    private static readonly string[] BuiltInDefaultNamespaces =
    [
        "Robust.Client.UserInterface",
        "Robust.Client.UserInterface.Controls",
        "Robust.Client.UserInterface.CustomControls",
        "Robust.Client.Graphics"
    ];

    private sealed record ParsedProperty(string Name, string TypeName);
    private sealed record ParsedEvent(string Name, string HandlerType);
    private sealed record ParsedAttachedProperty(string Name, string TypeName);

    private sealed class ParsedClassFragment
    {
        public required string Name { get; init; }
        public required string Namespace { get; init; }
        public required string SourceFile { get; init; }
        public bool IsAbstract { get; init; }
        public List<string> BaseNames { get; } = [];
        public List<string> Usings { get; } = [];
        public List<ParsedProperty> Properties { get; } = [];
        public List<ParsedAttachedProperty> AttachedProperties { get; } = [];
        public List<ParsedEvent> Events { get; } = [];
    }

    private sealed class MergedClass
    {
        public required string Name { get; init; }
        public required string Namespace { get; init; }
        public string FullName => string.IsNullOrEmpty(Namespace) ? Name : $"{Namespace}.{Name}";
        public string? SourceFile { get; set; }
        public bool IsAbstract { get; set; }
        public HashSet<string> BaseNames { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Usings { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> AttachedProperties { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Events { get; } = new(StringComparer.Ordinal);
        public string? ResolvedBaseFullName { get; set; }
    }

    private sealed class FileScanResult
    {
        public List<ParsedClassFragment> Classes { get; } = [];
        public List<(string Key, List<string> Values)> Enums { get; } = [];
        public List<string> DefaultXmlnsNamespaces { get; } = [];
    }

    private readonly object _lock = new();
    private CancellationTokenSource? _scanCts;
    private Task<ControlCatalogDto> _scanTask = Task.FromResult(CreateEmptyCatalog(isScanning: false));
    private ControlCatalogDto _latest = CreateEmptyCatalog(isScanning: false);
    private string? _lastRootPath;

    public void StartScan(string rootPath)
    {
        lock (_lock)
        {
            _lastRootPath = rootPath;
            _scanCts?.Cancel();
            _scanCts?.Dispose();
            var cts = new CancellationTokenSource();
            _scanCts = cts;
            var token = cts.Token;

            _latest = CreateEmptyCatalog(isScanning: true);
            _scanTask = Task.Run(() => RunScan(rootPath, token));
        }
    }


    public async Task<ControlCatalogDto> GetCatalogAsync(bool wait, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task<ControlCatalogDto> task;
            ControlCatalogDto snapshot;

            lock (_lock)
            {
                task = _scanTask;
                snapshot = _latest;
            }

            if (!wait || task.IsCompleted)
                return snapshot;

            var result = await task.WaitAsync(cancellationToken);

            // Если во время ожидания запустился новый скан, дожидаемся его
            lock (_lock)
            {
                if (_scanTask == task)
                    return result;
            }
        }
    }

    public Task<ControlCatalogDto> RescanAsync(string rootPath, CancellationToken cancellationToken)
    {
        StartScan(rootPath);
        return GetCatalogAsync(wait: true, cancellationToken);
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

    private ControlCatalogDto RunScan(string rootPath, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var filesToScan = CollectCsFiles(rootPath, token);
            var results = new ConcurrentBag<FileScanResult>();
            var parsedCount = 0;

            Parallel.ForEach(
                filesToScan,
                new ParallelOptions { CancellationToken = token },
                item =>
                {
                    string text;
                    try
                    {
                        text = File.ReadAllText(item.FullPath);
                    }
                    catch
                    {
                        return;
                    }

                    // Быстрый отсев файлов без нужных конструкций
                    if (item.EnumsOnly)
                    {
                        if (!text.Contains("enum ", StringComparison.Ordinal))
                            return;
                    }
                    else
                    {
                        if (!text.Contains("class ", StringComparison.Ordinal) &&
                            !text.Contains("enum ", StringComparison.Ordinal) &&
                            !text.Contains("XmlnsDefinition", StringComparison.Ordinal))
                        {
                            return;
                        }
                    }

                    Interlocked.Increment(ref parsedCount);
                    var parsed = ParseCsFile(text, item.RelativePath, item.EnumsOnly);
                    if (parsed.Classes.Count > 0 || parsed.Enums.Count > 0 || parsed.DefaultXmlnsNamespaces.Count > 0)
                    {
                        results.Add(parsed);
                    }
                });

            token.ThrowIfCancellationRequested();

            var mergedClasses = new Dictionary<string, MergedClass>(StringComparer.Ordinal);
            var enums = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var defaultNamespaces = new HashSet<string>(BuiltInDefaultNamespaces, StringComparer.Ordinal);

            foreach (var res in results)
            {
                foreach (var ns in res.DefaultXmlnsNamespaces)
                    defaultNamespaces.Add(ns);

                foreach (var (enumKey, enumValues) in res.Enums)
                {
                    if (enumValues.Count > 0)
                        enums[enumKey] = enumValues;
                }

                foreach (var frag in res.Classes)
                {
                    var fullName = string.IsNullOrEmpty(frag.Namespace)
                        ? frag.Name
                        : $"{frag.Namespace}.{frag.Name}";

                    if (!mergedClasses.TryGetValue(fullName, out var mc))
                    {
                        mc = new MergedClass
                        {
                            Name = frag.Name,
                            Namespace = frag.Namespace,
                            SourceFile = frag.SourceFile
                        };
                        mergedClasses[fullName] = mc;
                    }

                    if (frag.IsAbstract)
                        mc.IsAbstract = true;

                    if (mc.SourceFile == null || frag.SourceFile.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
                        mc.SourceFile = frag.SourceFile;

                    foreach (var b in frag.BaseNames) mc.BaseNames.Add(b);
                    foreach (var u in frag.Usings) mc.Usings.Add(u);
                    foreach (var p in frag.Properties) mc.Properties[p.Name] = p.TypeName;
                    foreach (var ap in frag.AttachedProperties) mc.AttachedProperties[ap.Name] = ap.TypeName;
                    foreach (var ev in frag.Events) mc.Events[ev.Name] = ev.HandlerType;
                }
            }

            // Если RobustToolbox не найден на диске, подмешиваем базовые контролы и enum'ы
            if (!mergedClasses.ContainsKey(ControlFullName))
            {
                SeedFallbackRobustControls(mergedClasses, enums);
            }

            // Добавляем XAML-директиву Access и коллекцию StyleClasses к базовому Control
            EnsureControlXamlSpecials(mergedClasses, enums);

            // Строим индекс коротких имен -> список классов
            var byShortName = new Dictionary<string, List<MergedClass>>(StringComparer.Ordinal);
            foreach (var mc in mergedClasses.Values)
            {
                if (!byShortName.TryGetValue(mc.Name, out var list))
                {
                    list = [];
                    byShortName[mc.Name] = list;
                }
                list.Add(mc);
            }

            // Разрешаем BaseType для каждого класса
            foreach (var mc in mergedClasses.Values)
            {
                mc.ResolvedBaseFullName = ResolveBaseClass(mc, mergedClasses, byShortName);
            }

            // Отбираем все классы, наследующиеся от Robust.Client.UserInterface.Control
            var controlMemo = new Dictionary<string, bool>(StringComparer.Ordinal);
            bool IsControlClass(string fullName, HashSet<string> visiting)
            {
                if (fullName == ControlFullName)
                    return true;

                if (controlMemo.TryGetValue(fullName, out var cached))
                    return cached;

                if (!visiting.Add(fullName))
                    return false;

                var result = false;
                if (mergedClasses.TryGetValue(fullName, out var mc) && mc.ResolvedBaseFullName != null)
                {
                    result = IsControlClass(mc.ResolvedBaseFullName, visiting);
                }

                visiting.Remove(fullName);
                controlMemo[fullName] = result;
                return result;
            }

            // Быстрый индекс enum'ов по короткому имени для сопоставления типов свойств
            var enumShortLookup = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var key in enums.Keys)
            {
                var lastDot = key.LastIndexOf('.');
                var shortName = lastDot >= 0 ? key[(lastDot + 1)..] : key;
                enumShortLookup.TryAdd(shortName, key);
            }

            var controls = new List<ControlInfoDto>();
            foreach (var mc in mergedClasses.Values)
            {
                if (!IsControlClass(mc.FullName, new HashSet<string>(StringComparer.Ordinal)))
                    continue;

                var props = mc.Properties
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => BuildPropertyDto(kv.Key, kv.Value, mc.Name, isAttached: false, ownerType: null, enums, enumShortLookup))
                    .ToList();

                var attached = mc.AttachedProperties
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => BuildPropertyDto(kv.Key, kv.Value, mc.Name, isAttached: true, ownerType: mc.Name, enums, enumShortLookup))
                    .ToList();

                var events = mc.Events
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => new ControlEventDto(kv.Key, kv.Value))
                    .ToList();

                controls.Add(new ControlInfoDto(
                    Name: mc.Name,
                    FullName: mc.FullName,
                    Namespace: mc.Namespace,
                    BaseType: mc.ResolvedBaseFullName,
                    IsAbstract: mc.IsAbstract,
                    SourceFile: mc.SourceFile,
                    Properties: props,
                    AttachedProperties: attached,
                    Events: events
                ));
            }

            controls.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            sw.Stop();

            var catalog = new ControlCatalogDto(
                IsReady: true,
                IsScanning: false,
                ScannedFilesCount: parsedCount,
                ControlsCount: controls.Count,
                EnumsCount: enums.Count,
                ElapsedMs: sw.ElapsedMilliseconds,
                Error: null,
                Enums: enums,
                DefaultXmlnsNamespaces: defaultNamespaces.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                Controls: controls
            );

            lock (_lock)
            {
                if (_lastRootPath == rootPath)
                    _latest = catalog;
            }

            logs.Info("Roslyn", $"Indexed {controls.Count} controls and {enums.Count} enums from {parsedCount} files in {sw.ElapsedMilliseconds} ms");
            return catalog;
        }
        catch (OperationCanceledException)
        {
            return CreateEmptyCatalog(isScanning: false);
        }
        catch (Exception ex)
        {
            sw.Stop();
            logs.Error("Roslyn", $"Scan failed: {ex.Message}", ex.ToString());
            var failed = new ControlCatalogDto(
                IsReady: false,
                IsScanning: false,
                ScannedFilesCount: 0,
                ControlsCount: 0,
                EnumsCount: 0,
                ElapsedMs: sw.ElapsedMilliseconds,
                Error: ex.Message,
                Enums: new Dictionary<string, List<string>>(),
                DefaultXmlnsNamespaces: BuiltInDefaultNamespaces.ToList(),
                Controls: []
            );

            lock (_lock)
            {
                if (_lastRootPath == rootPath)
                    _latest = failed;
            }

            return failed;
        }
    }

    private static List<(string FullPath, string RelativePath, bool EnumsOnly)> CollectCsFiles(string rootPath, CancellationToken token)
    {
        var result = new List<(string, string, bool)>(4096);
        var clientRoots = new[]
        {
            Path.Combine(rootPath, "RobustToolbox", "Robust.Client"),
            Path.Combine(rootPath, "Content.Client")
        };
        var sharedRoots = new[]
        {
            Path.Combine(rootPath, "RobustToolbox", "Robust.Shared"),
            Path.Combine(rootPath, "Content.Shared")
        };

        var foundAnyClient = false;
        foreach (var dir in clientRoots)
        {
            if (Directory.Exists(dir))
            {
                foundAnyClient = true;
                EnumerateCsRecursive(dir, rootPath, enumsOnly: false, result, token);
            }
        }

        foreach (var dir in sharedRoots)
        {
            if (Directory.Exists(dir))
            {
                EnumerateCsRecursive(dir, rootPath, enumsOnly: true, result, token);
            }
        }

        // Если нестандартная структура репозитория — сканируем корень целиком
        if (!foundAnyClient)
        {
            EnumerateCsRecursive(rootPath, rootPath, enumsOnly: false, result, token);
        }

        return result;
    }

    private static void EnumerateCsRecursive(
        string startDir,
        string rootPath,
        bool enumsOnly,
        List<(string FullPath, string RelativePath, bool EnumsOnly)> output,
        CancellationToken token)
    {
        var stack = new Stack<string>();
        stack.Push(startDir);

        while (stack.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(dir);
            }
            catch
            {
                continue;
            }

            foreach (var sub in subDirs)
            {
                var name = Path.GetFileName(sub);
                if (!IgnoredDirs.Contains(name))
                    stack.Push(sub);
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, "*.cs");
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                var rel = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
                output.Add((file, rel, enumsOnly));
            }
        }
    }

    private static FileScanResult ParseCsFile(string text, string relativePath, bool enumsOnly)
    {
        var res = new FileScanResult();
        var tree = CSharpSyntaxTree.ParseText(text);
        var root = tree.GetCompilationUnitRoot();

        // 1. [assembly: XmlnsDefinition("https://spacestation14.io", "...")]
        if (!enumsOnly)
        {
            foreach (var attrList in root.AttributeLists)
            {
                if (attrList.Target?.Identifier.Text != "assembly")
                    continue;

                foreach (var attr in attrList.Attributes)
                {
                    var attrName = attr.Name.ToString();
                    if (!attrName.EndsWith("XmlnsDefinition", StringComparison.Ordinal) &&
                        !attrName.EndsWith("XmlnsDefinitionAttribute", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var args = attr.ArgumentList?.Arguments;
                    if (args == null || args.Value.Count < 2)
                        continue;

                    var uri = ExtractStringLiteral(args.Value[0].Expression);
                    var ns = ExtractStringLiteral(args.Value[1].Expression);
                    if (uri == DefaultXmlnsUri && !string.IsNullOrWhiteSpace(ns))
                    {
                        res.DefaultXmlnsNamespaces.Add(ns);
                    }
                }
            }
        }

        // 2. Все enum'ы (включая вложенные в классы, например BoxContainer.LayoutOrientation)
        foreach (var enumDecl in root.DescendantNodes().OfType<EnumDeclarationSyntax>())
        {
            var members = enumDecl.Members.Select(m => m.Identifier.Text).ToList();
            if (members.Count == 0)
                continue;

            var parentClass = enumDecl.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault();
            var key = parentClass != null
                ? $"{parentClass.Identifier.Text}.{enumDecl.Identifier.Text}"
                : enumDecl.Identifier.Text;

            res.Enums.Add((key, members));
        }

        if (enumsOnly)
            return res;

        var fileUsings = root.Usings
            .Where(u => u.Name != null && u.Alias == null && !u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
            .Select(u => u.Name!.ToString())
            .ToList();

        // 3. Классы (включая partial)
        foreach (var classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            // Пропускаем private/protected вложенные классы — их нельзя инстанцировать из XAML
            if (classDecl.Modifiers.Any(SyntaxKind.PrivateKeyword) ||
                classDecl.Modifiers.Any(SyntaxKind.ProtectedKeyword))
            {
                continue;
            }

            var ns = GetNamespace(classDecl);
            var frag = new ParsedClassFragment
            {
                Name = classDecl.Identifier.Text,
                Namespace = ns,
                SourceFile = relativePath,
                IsAbstract = classDecl.Modifiers.Any(SyntaxKind.AbstractKeyword)
            };

            frag.Usings.AddRange(fileUsings);

            // Также собираем using внутри namespace { ... }
            foreach (var nsDecl in classDecl.Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
            {
                foreach (var u in nsDecl.Usings)
                {
                    if (u.Name != null && u.Alias == null && !u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                        frag.Usings.Add(u.Name.ToString());
                }
            }

            if (classDecl.BaseList != null)
            {
                foreach (var baseType in classDecl.BaseList.Types)
                {
                    var normalizedBase = StripGenericArgs(baseType.Type);
                    if (!string.IsNullOrWhiteSpace(normalizedBase))
                        frag.BaseNames.Add(normalizedBase);
                }
            }

            foreach (var member in classDecl.Members)
            {
                switch (member)
                {
                    case PropertyDeclarationSyntax prop:
                        if (!prop.Modifiers.Any(SyntaxKind.PublicKeyword) ||
                            prop.Modifiers.Any(SyntaxKind.StaticKeyword))
                        {
                            break;
                        }

                        var propName = prop.Identifier.Text;
                        if (HasPublicSetter(prop) || propName == "StyleClasses")
                        {
                            frag.Properties.Add(new ParsedProperty(propName, prop.Type.ToString()));
                        }
                        break;

                    case EventFieldDeclarationSyntax evtField:
                        if (!evtField.Modifiers.Any(SyntaxKind.PublicKeyword) ||
                            evtField.Modifiers.Any(SyntaxKind.StaticKeyword))
                        {
                            break;
                        }

                        var evtFieldType = evtField.Declaration.Type.ToString();
                        foreach (var variable in evtField.Declaration.Variables)
                        {
                            frag.Events.Add(new ParsedEvent(variable.Identifier.Text, evtFieldType));
                        }
                        break;

                    case EventDeclarationSyntax evtDecl:
                        if (!evtDecl.Modifiers.Any(SyntaxKind.PublicKeyword) ||
                            evtDecl.Modifiers.Any(SyntaxKind.StaticKeyword))
                        {
                            break;
                        }

                        frag.Events.Add(new ParsedEvent(evtDecl.Identifier.Text, evtDecl.Type.ToString()));
                        break;

                    case MethodDeclarationSyntax method:
                        if (!method.Modifiers.Any(SyntaxKind.PublicKeyword) ||
                            !method.Modifiers.Any(SyntaxKind.StaticKeyword))
                        {
                            break;
                        }

                        var mName = method.Identifier.Text;
                        if (mName.Length > 3 &&
                            mName.StartsWith("Set", StringComparison.Ordinal) &&
                            char.IsUpper(mName[3]) &&
                            method.ParameterList.Parameters.Count == 2)
                        {
                            var firstParamType = method.ParameterList.Parameters[0].Type?.ToString() ?? string.Empty;
                            if (firstParamType == "Control" || firstParamType.EndsWith(".Control", StringComparison.Ordinal))
                            {
                                var secondType = method.ParameterList.Parameters[1].Type?.ToString() ?? "object";
                                frag.AttachedProperties.Add(new ParsedAttachedProperty(mName[3..], secondType));
                            }
                        }
                        break;
                }
            }

            res.Classes.Add(frag);
        }

        return res;
    }

    private static bool HasPublicSetter(PropertyDeclarationSyntax prop)
    {
        if (prop.AccessorList == null)
            return false;

        foreach (var acc in prop.AccessorList.Accessors)
        {
            if (!acc.IsKind(SyntaxKind.SetAccessorDeclaration) &&
                !acc.IsKind(SyntaxKind.InitAccessorDeclaration))
            {
                continue;
            }

            if (acc.Modifiers.Any(SyntaxKind.PrivateKeyword) ||
                acc.Modifiers.Any(SyntaxKind.ProtectedKeyword) ||
                acc.Modifiers.Any(SyntaxKind.InternalKeyword))
            {
                return false;
            }

            return true;
        }

        return false;
    }

    private static string? ResolveBaseClass(
        MergedClass mc,
        Dictionary<string, MergedClass> mergedClasses,
        Dictionary<string, List<MergedClass>> byShortName)
    {
        foreach (var rawBase in mc.BaseNames)
        {
            if (rawBase is "object" or "Object" or "IDisposable")
                continue;

            // 1. Точное совпадение полного имени
            if (mergedClasses.ContainsKey(rawBase))
                return rawBase;

            // 2. Поиск по короткому имени
            var lastDot = rawBase.LastIndexOf('.');
            var shortName = lastDot >= 0 ? rawBase[(lastDot + 1)..] : rawBase;
            var qualifier = lastDot >= 0 ? rawBase[..lastDot] : null;

            if (!byShortName.TryGetValue(shortName, out var candidates) || candidates.Count == 0)
                continue;

            if (candidates.Count == 1)
                return candidates[0].FullName;

            if (qualifier != null)
            {
                var qualMatch = candidates.FirstOrDefault(c =>
                    c.Namespace.EndsWith(qualifier, StringComparison.Ordinal));
                if (qualMatch != null)
                    return qualMatch.FullName;
            }

            var sameNs = candidates.FirstOrDefault(c => c.Namespace == mc.Namespace);
            if (sameNs != null)
                return sameNs.FullName;

            var usingMatch = candidates.FirstOrDefault(c => mc.Usings.Contains(c.Namespace));
            if (usingMatch != null)
                return usingMatch.FullName;

            var robustUiMatch = candidates.FirstOrDefault(c =>
                c.Namespace.StartsWith("Robust.Client.UserInterface", StringComparison.Ordinal));
            if (robustUiMatch != null)
                return robustUiMatch.FullName;

            return candidates[0].FullName;
        }

        return null;
    }

    private static ControlPropertyDto BuildPropertyDto(
        string propName,
        string typeName,
        string className,
        bool isAttached,
        string? ownerType,
        Dictionary<string, List<string>> enums,
        Dictionary<string, string> enumShortLookup)
    {
        var cleanType = typeName.Trim().TrimEnd('?');
        var lastDot = cleanType.LastIndexOf('.');
        var shortType = lastDot >= 0 ? cleanType[(lastDot + 1)..] : cleanType;

        if (shortType is "bool" or "Boolean")
            return new ControlPropertyDto(propName, typeName, "bool", null, isAttached, ownerType);

        if (shortType is "string" or "String")
            return new ControlPropertyDto(propName, typeName, "string", null, isAttached, ownerType);

        if (shortType is "int" or "Int32" or "uint" or "UInt32" or "float" or "Single" or "double" or "Double" or "byte" or "short" or "long" or "decimal")
            return new ControlPropertyDto(propName, typeName, "number", null, isAttached, ownerType);

        if (shortType is "Vector2" or "Vector2i")
            return new ControlPropertyDto(propName, typeName, "vector2", null, isAttached, ownerType);

        if (shortType is "Thickness")
            return new ControlPropertyDto(propName, typeName, "thickness", null, isAttached, ownerType);

        if (shortType is "Color")
            return new ControlPropertyDto(propName, typeName, "color", null, isAttached, ownerType);

        // Проверяем вложенный enum текущего класса (например, BoxContainer.LayoutOrientation)
        var nestedKey = $"{className}.{shortType}";
        if (enums.ContainsKey(nestedKey))
            return new ControlPropertyDto(propName, typeName, "enum", nestedKey, isAttached, ownerType);

        if (enums.ContainsKey(cleanType))
            return new ControlPropertyDto(propName, typeName, "enum", cleanType, isAttached, ownerType);

        if (enums.ContainsKey(shortType))
            return new ControlPropertyDto(propName, typeName, "enum", shortType, isAttached, ownerType);

        if (enumShortLookup.TryGetValue(shortType, out var matchedKey))
            return new ControlPropertyDto(propName, typeName, "enum", matchedKey, isAttached, ownerType);

        return new ControlPropertyDto(propName, typeName, "object", null, isAttached, ownerType);
    }

    private static string GetNamespace(SyntaxNode node)
    {
        var parts = node.Ancestors()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Select(n => n.Name.ToString())
            .Reverse();

        return string.Join(".", parts);
    }

    private static string StripGenericArgs(TypeSyntax type)
    {
        return type switch
        {
            GenericNameSyntax g => g.Identifier.Text,
            QualifiedNameSyntax q => $"{StripGenericArgs(q.Left)}.{StripGenericArgs(q.Right)}",
            SimpleNameSyntax s => s.Identifier.Text,
            _ => type.ToString()
        };
    }

    private static string? ExtractStringLiteral(ExpressionSyntax expr)
    {
        return expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
            ? lit.Token.ValueText
            : null;
    }

    private static void EnsureControlXamlSpecials(
        Dictionary<string, MergedClass> mergedClasses,
        Dictionary<string, List<string>> enums)
    {
        enums.TryAdd("XamlAccessModifier", ["Public", "Internal", "Protected", "Private"]);

        if (mergedClasses.TryGetValue(ControlFullName, out var control))
        {
            control.Properties.TryAdd("Access", "XamlAccessModifier");
            control.Properties.TryAdd("StyleClasses", "string");
            control.Properties.TryAdd("Name", "string");
        }
    }

    private static void SeedFallbackRobustControls(
        Dictionary<string, MergedClass> classes,
        Dictionary<string, List<string>> enums)
    {
        enums.TryAdd("Control.HAlignment", ["Stretch", "Left", "Center", "Right"]);
        enums.TryAdd("Control.VAlignment", ["Stretch", "Top", "Center", "Bottom"]);
        enums.TryAdd("Control.MouseFilterMode", ["Stop", "Pass", "Ignore"]);
        enums.TryAdd("BoxContainer.LayoutOrientation", ["Horizontal", "Vertical"]);
        enums.TryAdd("TextureRect.StretchMode", ["Scale", "Tile", "Keep", "KeepCentered", "KeepAspect", "KeepAspectCentered", "KeepAspectCovered"]);
        enums.TryAdd("Label.AlignMode", ["Left", "Center", "Right", "Fill"]);

        MergedClass Add(string ns, string name, string? baseName, bool isAbstract = false)
        {
            var full = $"{ns}.{name}";
            if (!classes.TryGetValue(full, out var mc))
            {
                mc = new MergedClass { Name = name, Namespace = ns, IsAbstract = isAbstract };
                if (baseName != null) mc.BaseNames.Add(baseName);
                classes[full] = mc;
            }
            return mc;
        }

        var ctrl = Add("Robust.Client.UserInterface", "Control", null);
        ctrl.Properties["Name"] = "string";
        ctrl.Properties["Visible"] = "bool";
        ctrl.Properties["HorizontalExpand"] = "bool";
        ctrl.Properties["VerticalExpand"] = "bool";
        ctrl.Properties["HorizontalAlignment"] = "Control.HAlignment";
        ctrl.Properties["VerticalAlignment"] = "Control.VAlignment";
        ctrl.Properties["Margin"] = "Thickness";
        ctrl.Properties["MinSize"] = "Vector2";
        ctrl.Properties["MaxSize"] = "Vector2";
        ctrl.Properties["SetSize"] = "Vector2";
        ctrl.Properties["MinWidth"] = "float";
        ctrl.Properties["MinHeight"] = "float";
        ctrl.Properties["MaxWidth"] = "float";
        ctrl.Properties["MaxHeight"] = "float";
        ctrl.Properties["SetWidth"] = "float";
        ctrl.Properties["SetHeight"] = "float";
        ctrl.Properties["SizeFlagsStretchRatio"] = "float";
        ctrl.Properties["ToolTip"] = "string";
        ctrl.Properties["Modulate"] = "Color";
        ctrl.Properties["ModulateSelfOverride"] = "Color";
        ctrl.Properties["MouseFilter"] = "Control.MouseFilterMode";
        ctrl.Properties["RectClipContent"] = "bool";
        ctrl.Properties["ReservesSpace"] = "bool";
        ctrl.Properties["StyleClasses"] = "string";

        Add("Robust.Client.UserInterface.Controls", "Container", ControlFullName);

        var box = Add("Robust.Client.UserInterface.Controls", "BoxContainer", "Container");
        box.Properties["Orientation"] = "BoxContainer.LayoutOrientation";
        box.Properties["SeparationOverride"] = "int";

        var grid = Add("Robust.Client.UserInterface.Controls", "GridContainer", "Container");
        grid.Properties["Columns"] = "int";
        grid.Properties["HSeparationOverride"] = "int";
        grid.Properties["VSeparationOverride"] = "int";

        var scroll = Add("Robust.Client.UserInterface.Controls", "ScrollContainer", "Container");
        scroll.Properties["HScrollEnabled"] = "bool";
        scroll.Properties["VScrollEnabled"] = "bool";

        var tab = Add("Robust.Client.UserInterface.Controls", "TabContainer", "Container");
        tab.Properties["CurrentTab"] = "int";
        tab.Properties["TabsVisible"] = "bool";
        tab.AttachedProperties["TabTitle"] = "string";
        tab.AttachedProperties["TabVisible"] = "bool";
        tab.Events["OnTabChanged"] = "Action<int>?";

        var layout = Add("Robust.Client.UserInterface.Controls", "LayoutContainer", "Container");
        layout.AttachedProperties["AnchorLeft"] = "float";
        layout.AttachedProperties["AnchorTop"] = "float";
        layout.AttachedProperties["AnchorRight"] = "float";
        layout.AttachedProperties["AnchorBottom"] = "float";
        layout.AttachedProperties["MarginLeft"] = "float";
        layout.AttachedProperties["MarginTop"] = "float";
        layout.AttachedProperties["MarginRight"] = "float";
        layout.AttachedProperties["MarginBottom"] = "float";

        Add("Robust.Client.UserInterface.Controls", "PanelContainer", "Container");
        Add("Robust.Client.UserInterface.Controls", "CenterContainer", "Container");
        Add("Robust.Client.UserInterface.Controls", "SplitContainer", "Container");

        var baseWin = Add("Robust.Client.UserInterface.CustomControls", "BaseWindow", ControlFullName, isAbstract: true);
        baseWin.Events["OnClose"] = "Action?";

        var defWin = Add("Robust.Client.UserInterface.CustomControls", "DefaultWindow", "BaseWindow");
        defWin.Properties["Title"] = "string";

        var baseBtn = Add("Robust.Client.UserInterface.Controls", "BaseButton", ControlFullName, isAbstract: true);
        baseBtn.Properties["Disabled"] = "bool";
        baseBtn.Properties["ToggleMode"] = "bool";
        baseBtn.Properties["Pressed"] = "bool";
        baseBtn.Events["OnPressed"] = "Action<ButtonEventArgs>?";
        baseBtn.Events["OnToggled"] = "Action<ButtonToggledEventArgs>?";

        var btn = Add("Robust.Client.UserInterface.Controls", "Button", "BaseButton");
        btn.Properties["Text"] = "string";
        btn.Properties["TextAlign"] = "Label.AlignMode";

        var chk = Add("Robust.Client.UserInterface.Controls", "CheckBox", "Button");
        chk.Properties["Text"] = "string";

        var lbl = Add("Robust.Client.UserInterface.Controls", "Label", ControlFullName);
        lbl.Properties["Text"] = "string";
        lbl.Properties["Align"] = "Label.AlignMode";
        lbl.Properties["FontColorOverride"] = "Color";
        lbl.Properties["ClipText"] = "bool";

        var rich = Add("Robust.Client.UserInterface.Controls", "RichTextLabel", ControlFullName);
        rich.Properties["Text"] = "string";

        var line = Add("Robust.Client.UserInterface.Controls", "LineEdit", ControlFullName);
        line.Properties["Text"] = "string";
        line.Properties["PlaceHolder"] = "string";
        line.Properties["Editable"] = "bool";
        line.Events["OnTextChanged"] = "Action<LineEditEventArgs>?";
        line.Events["OnTextEntered"] = "Action<LineEditEventArgs>?";

        var tex = Add("Robust.Client.UserInterface.Controls", "TextureRect", ControlFullName);
        tex.Properties["TexturePath"] = "string";
        tex.Properties["Stretch"] = "TextureRect.StretchMode";
        tex.Properties["TextureScale"] = "Vector2";
    }

    private static ControlCatalogDto CreateEmptyCatalog(bool isScanning) => new(
        IsReady: false,
        IsScanning: isScanning,
        ScannedFilesCount: 0,
        ControlsCount: 0,
        EnumsCount: 0,
        ElapsedMs: 0,
        Error: null,
        Enums: new Dictionary<string, List<string>>(),
        DefaultXmlnsNamespaces: BuiltInDefaultNamespaces.ToList(),
        Controls: []
    );
}
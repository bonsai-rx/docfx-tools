#:package System.Reflection.MetadataLoadContext@8.0.0
#:package YamlDotNet@18.1.2
#:package Microsoft.NETFramework.ReferenceAssemblies.net472@1.0.3
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;

static class Program
{
    const string HelpText = """
        Usage: dotnet run generate-operator-reference.cs -- [options] [<assembly>...]

        Writes a docfx UniversalReference page for each Bonsai operator declared in the
        specified assemblies, with one row for each overload and property of the operator.
        An operator is a public class that derives from ExpressionBuilder or has a Combinator
        attribute, abstract operators included, and the assemblies are read as metadata only,
        so no operator code runs. The page of an operator shown in the Bonsai toolbox has a
        workflow file next to it, holding a single node of the operator, from which an image
        of the node can be exported.

        The output folder also receives a toc.yml listing the operators by namespace, an
        operators.md list of the operators for inclusion in a page, and a filter.yml for
        docfx metadata excluding the C# pages of the documented operators. Existing files are
        overwritten and no file is deleted. The repository root is the closest folder above
        the working directory that holds a .git entry.

        Arguments:
          <assembly>             Assembly to document, built for .NET Framework. The XML
                                 documentation file next to it is read when present. Defaults
                                 to the assembly of each project built for .NET Framework under
                                 artifacts/bin at the repository root.

        Options:
          -l, --lib <folder>     Folder searched recursively for referenced assemblies. Can be
                                 repeated. The folders of the documented assemblies and the
                                 .bonsai/Packages folder at the repository root are always
                                 searched.
          -o, --output <folder>  Output folder. Defaults to artifacts/docs/operators at the
                                 repository root.
          -f, --filter <file>    docfx filter file whose rules are copied into the generated
                                 filter.yml, after the rules excluding the operators.
          --framework <folder>   .NET Framework 4.7.2 reference assemblies. Defaults to the
                                 Microsoft.NETFramework.ReferenceAssemblies.net472 package in
                                 the NuGet packages folder.
          -h, --help             Show this help and exit.
        """;

    static int Main(string[] args)
    {
        var assemblies = new List<string>();
        var libs = new List<string>();
        string? output = null;
        string? filter = null;
        string? framework = null;
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string Value()
            {
                if (i + 1 >= args.Length) throw new UsageException($"{arg} requires a value.");
                return args[++i];
            }

            switch (arg)
            {
                case "-h":
                case "--help":
                    Console.WriteLine(HelpText);
                    return 0;
                case "-l":
                case "--lib":
                    libs.Add(Value());
                    break;
                case "-o":
                case "--output":
                    output = Value();
                    break;
                case "-f":
                case "--filter":
                    filter = Value();
                    break;
                case "--framework":
                    framework = Value();
                    break;
                default:
                    if (arg.StartsWith('-')) return UsageError($"unknown option {arg}");
                    assemblies.Add(Path.GetFullPath(arg));
                    break;
            }
        }

        try
        {
            var root = FindRepositoryRoot(Directory.GetCurrentDirectory());
            if (assemblies.Count == 0) assemblies.AddRange(FindAssemblies(root));
            if (assemblies.Count == 0) throw new UsageException("no assembly specified, and none found under artifacts/bin");
            foreach (var path in assemblies)
            {
                if (!File.Exists(path)) throw new UsageException($"assembly not found: {path}");
            }
            if (filter != null && !File.Exists(filter)) throw new UsageException($"filter not found: {filter}");

            output = Path.GetFullPath(output ?? Path.Combine(root, "artifacts", "docs", "operators"));
            framework ??= FindFrameworkReferences();
            libs.InsertRange(0, assemblies.Select(path => Path.GetDirectoryName(path)!));
            var packages = Path.Combine(root, ".bonsai", "Packages");
            if (Directory.Exists(packages)) libs.Add(packages);

            var stopwatch = Stopwatch.StartNew();
            var resolver = new PathAssemblyResolver(ResolveAssemblyPaths(assemblies, libs, framework));
            using var context = new MetadataLoadContext(resolver, "mscorlib");
            var generator = new OperatorReferenceGenerator(context);
            foreach (var path in assemblies)
            {
                generator.Add(context.LoadFromAssemblyPath(path));
            }

            Directory.CreateDirectory(output);
            var count = generator.Write(output, filter);
            Console.WriteLine($"Wrote {count.Operators} operators with {count.Members} overloads and properties to {output} in {stopwatch.Elapsed.TotalSeconds:0.00} s");
            return 0;
        }
        catch (UsageException ex)
        {
            return UsageError(ex.Message);
        }
    }

    static int UsageError(string message)
    {
        Console.Error.WriteLine("Usage: dotnet run generate-operator-reference.cs -- [options] [<assembly>...]");
        Console.Error.WriteLine($"error: {message}");
        return 2;
    }

    static string FindRepositoryRoot(string start)
    {
        for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) || File.Exists(Path.Combine(directory.FullName, ".git")))
            {
                return directory.FullName;
            }
        }
        return start;
    }

    static IEnumerable<string> FindAssemblies(string root)
    {
        var bin = Path.Combine(root, "artifacts", "bin");
        if (!Directory.Exists(bin)) yield break;
        foreach (var project in Directory.EnumerateDirectories(bin).OrderBy(path => path, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(project);
            var assembly = Directory.EnumerateDirectories(project, "release_net4*")
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(folder => Path.Combine(folder, name + ".dll"))
                .FirstOrDefault(File.Exists);
            if (assembly != null) yield return assembly;
        }
    }

    static string FindFrameworkReferences()
    {
        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (string.IsNullOrEmpty(packages))
        {
            packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        }

        var package = Path.Combine(packages, "microsoft.netframework.referenceassemblies.net472");
        var folder = Directory.Exists(package)
            ? Directory.GetDirectories(package)
                .Select(version => Path.Combine(version, "build", ".NETFramework", "v4.7.2"))
                .Where(Directory.Exists)
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .FirstOrDefault()
            : null;
        return folder ?? throw new UsageException("cannot find the .NET Framework 4.7.2 reference assemblies, specify them with --framework");
    }

    static IEnumerable<string> ResolveAssemblyPaths(List<string> assemblies, List<string> libs, string framework)
    {
        var paths = new Dictionary<string, (int Rank, string Path)>(StringComparer.OrdinalIgnoreCase);
        void Add(string path, int rank)
        {
            var name = Path.GetFileName(path);
            if (!paths.TryGetValue(name, out var current) || rank > current.Rank)
            {
                paths[name] = (rank, path);
            }
        }

        foreach (var path in Directory.EnumerateFiles(framework, "*.dll", SearchOption.AllDirectories))
        {
            Add(path, int.MaxValue - 1);
        }

        foreach (var lib in libs.Where(Directory.Exists))
        {
            foreach (var path in Directory.EnumerateFiles(lib, "*.dll", SearchOption.AllDirectories))
            {
                var rank = GetFrameworkRank(Path.GetRelativePath(lib, path));
                if (rank > 0) Add(path, rank);
            }
        }

        foreach (var path in assemblies)
        {
            Add(path, int.MaxValue);
        }
        return paths.Values.Select(entry => entry.Path);
    }

    static int GetFrameworkRank(string relativePath)
    {
        var segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(segment => segment.Equals("runtimes", StringComparison.OrdinalIgnoreCase))) return 0;
        var lib = Array.FindIndex(segments, segment => segment is "lib" or "ref");
        if (lib < 0 || lib + 2 >= segments.Length) return 1000;
        var tfm = segments[lib + 1].ToLowerInvariant();
        var match = Regex.Match(tfm, @"^net(\d+)$");
        if (match.Success) return 2000 + int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return tfm.StartsWith("netstandard", StringComparison.Ordinal) ? 100 : 0;
    }
}

sealed class UsageException(string message) : Exception(message);

sealed class OperatorReferenceGenerator(MetadataLoadContext context)
{
    const string ExpressionBuilderType = "Bonsai.Expressions.ExpressionBuilder";
    const string WorkflowExpressionBuilderInterface = "Bonsai.Expressions.IWorkflowExpressionBuilder";
    const string RequireSubjectInterface = "Bonsai.Expressions.IRequireSubject";
    const string SubjectBuilderType = "Bonsai.Expressions.SubjectBuilder";
    const string WorkflowExtension = ".bonsai";
    const string NamespaceFolder = "namespaces";
    const string WorkflowNamespace = "https://bonsai-rx.org/2018/workflow";
    static readonly Guid SourceLinkGuid = new("CC110556-A091-4D38-9FEC-25AB9A351A6A");
    static readonly Guid TypeDefinitionDocumentsGuid = new("932E74BC-DBA9-4478-8D46-0F32A7BAB3D3");

    static readonly Dictionary<string, string> Aliases = new()
    {
        ["System.Void"] = "void",
        ["System.Object"] = "object",
        ["System.String"] = "string",
        ["System.Boolean"] = "bool",
        ["System.Byte"] = "byte",
        ["System.SByte"] = "sbyte",
        ["System.Int16"] = "short",
        ["System.UInt16"] = "ushort",
        ["System.Int32"] = "int",
        ["System.UInt32"] = "uint",
        ["System.Int64"] = "long",
        ["System.UInt64"] = "ulong",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Decimal"] = "decimal",
        ["System.Char"] = "char"
    };

    static readonly ISerializer Serializer = new SerializerBuilder()
        .WithQuotingNecessaryStrings()
        .DisableAliases()
        .Build();

    static readonly Dictionary<string, (int Minimum, int Maximum)> ArgumentRangeBases = new()
    {
        ["Bonsai.Expressions.ZeroArgumentExpressionBuilder"] = (0, 0),
        ["Bonsai.Expressions.SingleArgumentExpressionBuilder"] = (1, 1),
        ["Bonsai.Expressions.SingleArgumentWorkflowExpressionBuilder"] = (1, 1),
        ["Bonsai.Expressions.SubjectBuilder"] = (1, 1),
        ["Bonsai.Expressions.SubjectBuilder`1"] = (0, 0)
    };

    static readonly HashSet<string> HiddenToolboxTypes = new(StringComparer.Ordinal)
    {
        "Bonsai.Expressions.CombinatorBuilder",
        "Bonsai.Expressions.DisableBuilder",
        "Bonsai.Expressions.ExternalizedProperty",
        "Bonsai.Expressions.InspectBuilder",
        "Bonsai.Expressions.SourceBuilder"
    };

    readonly List<Type> operators = [];
    readonly HashSet<string> namespaces = new(StringComparer.Ordinal);
    readonly Dictionary<string, Dictionary<string, XElement>> documentation = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Dictionary<int, string>> sourceUrls = new(StringComparer.OrdinalIgnoreCase);

    public void Add(Assembly assembly)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            foreach (var message in ex.LoaderExceptions.Select(loaderException => loaderException?.Message).Distinct())
            {
                Console.Error.WriteLine($"warning: {assembly.GetName().Name}: {message}");
            }
            types = ex.Types.Where(type => type != null).ToArray()!;
        }

        operators.AddRange(types.Where(IsOperator).OrderBy(type => type.FullName, StringComparer.Ordinal));
        foreach (var type in types.Where(type => type.IsPublic && !IsOperator(type) && FindAttribute(type, "System.ObsoleteAttribute") == null))
        {
            if (type.Namespace != null) namespaces.Add(type.Namespace);
        }
    }

    public (int Operators, int Members) Write(string output, string? filter)
    {
        var members = 0;
        foreach (var type in operators)
        {
            var items = GetItems(type);
            members += items.Count - 1;
            WriteYaml(Path.Combine(output, GetUid(type).Replace('`', '-') + ".yml"), "### YamlMime:UniversalReference", new Dictionary<string, object?> { ["items"] = items });
            if (IsToolboxOperator(type))
            {
                File.WriteAllText(Path.Combine(output, GetUid(type) + WorkflowExtension), GetWorkflow(type), new UTF8Encoding(true));
            }
        }

        WriteYaml(Path.Combine(output, "toc.yml"), "### YamlMime:TableOfContent", operators
            .GroupBy(type => type.Namespace ?? string.Empty)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new Dictionary<string, object?> { ["name"] = group.Key, ["topicUid"] = group.Key, ["type"] = "Namespace", ["items"] = GetTocItems(group) })
            .ToList());
        File.WriteAllText(Path.Combine(output, "operators.md"), GetIndex(), new UTF8Encoding(false));
        WriteNamespaces(output);
        WriteFilter(Path.Combine(output, "filter.yml"), filter);
        return (operators.Count, members);
    }

    static void WriteYaml(string path, string header, object value)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        writer.WriteLine(header);
        Serializer.Serialize(writer, value);
    }

    static List<Dictionary<string, object?>> GetTocItems(IEnumerable<Type> types)
    {
        return types.OrderBy(GetTitle, StringComparer.Ordinal).Select(type => new Dictionary<string, object?>
        {
            ["uid"] = GetUid(type),
            ["name"] = GetTitle(type),
            ["type"] = "Operator"
        }).ToList();
    }

    string GetIndex()
    {
        var builder = new StringBuilder();
        foreach (var group in operators.GroupBy(type => type.Namespace ?? string.Empty).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            builder.Append($"## {group.Key}\n\n");
            builder.Append(GetOperatorList(group)).Append('\n');
        }
        return builder.ToString();
    }

    string GetOperatorList(IEnumerable<Type> types)
    {
        var builder = new StringBuilder("<dl class=\"jumplist\">\n");
        foreach (var type in types.OrderBy(GetTitle, StringComparer.Ordinal))
        {
            var typeParameters = type.IsGenericTypeDefinition
                ? "&lt;" + string.Join(", ", type.GetGenericArguments().Select(argument => $"<var>{argument.Name}</var>")) + "&gt;"
                : string.Empty;
            builder.Append($"<dt><code class=\"signature\"><xref uid=\"{GetUid(type)}\" text=\"{WebUtility.HtmlEncode(GetDisplayName(type))}\"/>{typeParameters}</code></dt>\n");
            builder.Append($"<dd>\n\n{GetSummary(type)}\n\n</dd>\n");
        }
        return builder.Append("</dl>\n").ToString();
    }

    void WriteNamespaces(string output)
    {
        var folder = Path.Combine(output, NamespaceFolder);
        Directory.CreateDirectory(folder);
        foreach (var group in operators.GroupBy(type => type.Namespace ?? string.Empty).Where(group => group.Key.Length > 0))
        {
            File.WriteAllText(
                Path.Combine(folder, group.Key + ".md"),
                $"---\nuid: {group.Key}\noperators: *content\n---\n\n{GetOperatorList(group)}",
                new UTF8Encoding(false));
            if (namespaces.Contains(group.Key)) continue;
            WriteYaml(Path.Combine(folder, group.Key + ".yml"), "### YamlMime:ManagedReference", new Dictionary<string, object?>
            {
                ["items"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["uid"] = group.Key,
                        ["commentId"] = "N:" + group.Key,
                        ["id"] = group.Key,
                        ["children"] = new List<object?>(),
                        ["langs"] = new List<object?> { "csharp", "vb" },
                        ["name"] = group.Key,
                        ["nameWithType"] = group.Key,
                        ["fullName"] = group.Key,
                        ["type"] = "Namespace",
                        ["assemblies"] = group.Select(type => (object?)type.Assembly.GetName().Name).Distinct().ToList()
                    }
                }
            });
        }
    }

    void WriteFilter(string path, string? filter)
    {
        var rules = operators.GroupBy(type => type.Namespace ?? string.Empty)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new Dictionary<string, object?>
            {
                ["exclude"] = new Dictionary<string, object?>
                {
                    ["uidRegex"] = "^" + Regex.Escape(group.Key + ".") + "(" + string.Join("|", group.Select(type => Regex.Escape(GetUid(type)[(group.Key.Length + 1)..]))) + ")$",
                    ["type"] = "Type"
                }
            }).ToList();

        var root = new YamlMappingNode();
        var apiRules = (YamlSequenceNode)LoadYaml(new StringReader(Serializer.Serialize(rules)))!;
        root.Add("apiRules", apiRules);
        if (filter != null && LoadYaml(File.OpenText(filter)) is YamlMappingNode existing)
        {
            foreach (var (key, value) in existing.Children)
            {
                if (key is YamlScalarNode { Value: "apiRules" } && value is YamlSequenceNode existingRules)
                {
                    foreach (var rule in existingRules) apiRules.Add(rule);
                }
                else root.Add(key, value);
            }
        }

        using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        new YamlStream(new YamlDocument(root)).Save(writer, assignAnchors: false);
    }

    static YamlNode? LoadYaml(TextReader reader)
    {
        using (reader)
        {
            var stream = new YamlStream();
            stream.Load(reader);
            return stream.Documents.Count > 0 ? stream.Documents[0].RootNode : null;
        }
    }

    static bool IsOperator(Type type)
    {
        if (!type.IsPublic || !type.IsClass) return false;
        var isOperator = IsSubclassOf(type, ExpressionBuilderType) || FindAttribute(type, "Bonsai.CombinatorAttribute") != null;
        return isOperator && FindAttribute(type, "System.ObsoleteAttribute") == null;
    }

    static bool IsToolboxOperator(Type type)
    {
        if (!IsOperator(type) || type.ContainsGenericParameters || type.IsAbstract) return false;
        if (type.Assembly.GetName().Name == "Bonsai.Core" && HiddenToolboxTypes.Contains(type.FullName!)) return false;
        var visible = FindAttribute(type, "System.ComponentModel.DesignTimeVisibleAttribute");
        if (visible != null && !(visible.ConstructorArguments.Count > 0 && (bool)visible.ConstructorArguments[0].Value!)) return false;
        return type.GetConstructor(Type.EmptyTypes) != null;
    }

    List<Dictionary<string, object?>> GetItems(Type type)
    {
        var uid = GetUid(type);
        var operatorMap = new Dictionary<string, object?>
        {
            ["name"] = GetDisplayName(type),
            ["abstract"] = type.IsAbstract ? true : null,
            ["sealed"] = type.IsSealed && !type.IsAbstract ? true : null,
            ["typeParameters"] = type.IsGenericTypeDefinition ? type.GetGenericArguments().Select(argument => (object?)argument.Name).ToList() : null,
            ["interfaces"] = GetInterfaceReferences(type),
            ["constraints"] = GetConstraints(type.IsGenericTypeDefinition ? type.GetGenericArguments() : Type.EmptyTypes),
            ["namespace"] = type.Namespace,
            ["package"] = type.Assembly.GetName().Name,
            ["category"] = GetCategory(type),
            ["base"] = GetBaseReference(type),
            ["workflow"] = IsToolboxOperator(type) ? uid + WorkflowExtension : null,
            ["defaultProperty"] = GetString(FindAttribute(type, "System.ComponentModel.DefaultPropertyAttribute")),
            ["visualizer"] = GetVisualizer(type)
        };

        var children = new List<Dictionary<string, object?>>();
        if (!IsSubclassOf(type, ExpressionBuilderType)) children.AddRange(GetOverloads(type));
        else
        {
            operatorMap["builder"] = true;
            if (type.GetInterfaces().Any(candidate => candidate.FullName == WorkflowExpressionBuilderInterface)) operatorMap["nested"] = true;
            var range = GetArgumentRange(type);
            if (range is (int minimum, int maximum))
            {
                operatorMap["arity"] = new Dictionary<string, object?> { ["minimum"] = minimum, ["maximum"] = maximum };
            }
            operatorMap["subject"] = GetSubjectRole(type, range);
        }
        children.AddRange(GetProperties(type));
        children.ForEach(child => child["parent"] = uid);

        var item = new Dictionary<string, object?>
        {
            ["uid"] = uid,
            ["id"] = type.Name,
            ["name"] = GetTitle(type),
            ["fullName"] = uid,
            ["type"] = "class",
            ["langs"] = new List<object?> { "csharp" },
            ["summary"] = GetSummary(type),
            ["remarks"] = ToMarkdown(GetDocumentation(type.Assembly, "T:" + GetDocumentationName(type))?.Element("remarks")),
            ["syntax"] = type.IsGenericTypeDefinition ? new Dictionary<string, object?> { ["typeParameters"] = GetTypeParameterItems(type) } : null,
            ["children"] = children.Select(child => child["uid"]).ToList(),
            ["source"] = GetSourceUrl(type) is string url ? new Dictionary<string, object?> { ["href"] = url } : null,
            ["bonsai"] = new Dictionary<string, object?> { ["operator"] = Compact(operatorMap) }
        };
        return [Compact(item), .. children];
    }

    string? GetSummary(Type type)
    {
        return GetString(FindAttribute(type, "System.ComponentModel.DescriptionAttribute"))
            ?? ToMarkdown(GetDocumentation(type.Assembly, "T:" + GetDocumentationName(type))?.Element("summary"));
    }

    List<object?> GetTypeParameterItems(Type type)
    {
        return GetTypeParameterItems(type.GetGenericArguments(), GetDocumentation(type.Assembly, "T:" + GetDocumentationName(type)));
    }

    static List<object?> GetTypeParameterItems(Type[] typeParameters, XElement? docs)
    {
        return typeParameters.Select(argument => (object?)Compact(new Dictionary<string, object?>
        {
            ["id"] = argument.Name,
            ["description"] = ToMarkdown(docs?.Elements("typeparam").FirstOrDefault(element => (string?)element.Attribute("name") == argument.Name))
        })).ToList();
    }

    static Dictionary<string, object?>? GetBaseReference(Type type)
    {
        var baseType = type.BaseType;
        if (baseType == null || !IsOperator(baseType.IsGenericType ? baseType.GetGenericTypeDefinition() : baseType)) return null;
        var reference = GetTypeReference(baseType);
        if (!baseType.IsGenericType) reference["name"] = GetDisplayName(baseType);
        return reference;
    }

    static List<object?> GetInterfaceReferences(Type type)
    {
        var inherited = type.BaseType?.GetInterfaces() ?? Type.EmptyTypes;
        var interfaces = type.GetInterfaces()
            .Where(candidate => (candidate.IsGenericType ? candidate.GetGenericTypeDefinition() : candidate) is { IsPublic: true } or { IsNestedPublic: true })
            .Where(candidate => !inherited.Contains(candidate))
            .ToList();
        return interfaces
            .Where(candidate => !interfaces.Any(other => other != candidate && other.GetInterfaces().Contains(candidate)))
            .Select(candidate => (object?)GetTypeReference(candidate))
            .ToList();
    }

    static List<object?> GetConstraints(Type[] typeParameters)
    {
        var constraints = new List<object?>();
        foreach (var typeParameter in typeParameters)
        {
            var attributes = typeParameter.GenericParameterAttributes;
            var isStruct = (attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0;
            var references = new List<object?>();
            if ((attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0) references.Add(GetKeywordReference("class"));
            if (isStruct) references.Add(GetKeywordReference("struct"));
            references.AddRange(typeParameter.GetGenericParameterConstraints()
                .Where(constraint => constraint.FullName != "System.ValueType")
                .Select(constraint => (object?)GetTypeReference(constraint)));
            if (!isStruct && (attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0) references.Add(GetKeywordReference("new()"));
            if (references.Count == 0) continue;
            constraints.Add(new Dictionary<string, object?> { ["typeParameter"] = typeParameter.Name, ["constraints"] = references });
        }
        return constraints;
    }

    static Dictionary<string, object?>? GetComponentReference(CustomAttributeData? attribute)
    {
        if (attribute == null || attribute.ConstructorArguments.Count == 0) return null;
        switch (attribute.ConstructorArguments[0].Value)
        {
            case Type type:
                return GetTypeReference(type);
            case string typeName:
                var separator = typeName.IndexOf(',');
                var fullName = (separator >= 0 ? typeName[..separator] : typeName).Trim();
                var nested = fullName.IndexOf('+');
                return new Dictionary<string, object?>
                {
                    ["name"] = fullName[(fullName.LastIndexOf('.', nested >= 0 ? nested : fullName.Length - 1) + 1)..].Replace('+', '.'),
                    ["uid"] = fullName.Replace('+', '.')
                };
            default:
                return null;
        }
    }

    static Dictionary<string, object?> GetKeywordReference(string keyword)
    {
        return new Dictionary<string, object?> { ["name"] = keyword };
    }

    IEnumerable<Dictionary<string, object?>> GetProperties(Type type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var properties = new List<(int Depth, int Token, Dictionary<string, object?> Item)>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetMethod?.IsPublic != true) continue;
            if (!names.Add(property.Name)) continue;
            var attributes = GetPropertyAttributes(property);
            var browsable = FindAttribute(attributes, "System.ComponentModel.BrowsableAttribute")
                ?? FindAttribute(property.PropertyType, "System.ComponentModel.BrowsableAttribute");
            if (browsable != null && !(bool)browsable.ConstructorArguments[0].Value!) continue;
            var visible = FindAttribute(attributes, "System.ComponentModel.DesignTimeVisibleAttribute");
            if (visible != null && visible.ConstructorArguments.Count > 0 && !(bool)visible.ConstructorArguments[0].Value!) continue;

            var declaringType = property.DeclaringType!;
            var docs = GetDocumentation(declaringType.Assembly, "P:" + GetDocumentationName(declaringType) + "." + property.Name);
            var description = GetString(FindAttribute(attributes, "System.ComponentModel.DescriptionAttribute"));
            var propertyMap = new Dictionary<string, object?>
            {
                ["type"] = GetTypeReference(property.PropertyType),
                ["declaringType"] = declaringType != type ? GetTypeReference(declaringType) : null,
                ["default"] = GetDefaultValue(FindAttribute(attributes, "System.ComponentModel.DefaultValueAttribute")),
                ["range"] = GetRange(FindAttribute(attributes, "Bonsai.RangeAttribute")),
                ["editor"] = GetComponentReference(FindAttribute(attributes, "System.ComponentModel.EditorAttribute")),
                ["converter"] = GetComponentReference(FindAttribute(attributes, "System.ComponentModel.TypeConverterAttribute")),
                ["precision"] = GetPrecision(FindAttribute(attributes, "Bonsai.PrecisionAttribute")),
                ["obsolete"] = FindAttribute(attributes, "System.ObsoleteAttribute") != null ? true : null
            };

            var uid = GetUid(type) + "." + property.Name;
            properties.Add((GetInheritanceDepth(declaringType), property.MetadataToken, Compact(new Dictionary<string, object?>
            {
                ["uid"] = uid,
                ["id"] = property.Name,
                ["name"] = property.Name,
                ["fullName"] = uid,
                ["type"] = "property",
                ["langs"] = new List<object?> { "csharp" },
                ["summary"] = description ?? ToMarkdown(docs?.Element("summary")),
                ["bonsai"] = new Dictionary<string, object?> { ["property"] = Compact(propertyMap) }
            })));
        }

        return properties
            .OrderBy(property => property.Depth)
            .ThenBy(property => property.Token)
            .Select(property => property.Item);
    }

    static int GetInheritanceDepth(Type type)
    {
        var depth = 0;
        var baseType = type.BaseType;
        while (baseType != null)
        {
            depth++;
            baseType = baseType.BaseType;
        }
        return depth;
    }

    static List<CustomAttributeData> GetPropertyAttributes(PropertyInfo property)
    {
        var attributes = new List<CustomAttributeData>();
        for (var type = property.DeclaringType; type != null; type = type.BaseType)
        {
            var declared = type.GetProperty(property.Name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (declared == null) continue;
            attributes.AddRange(declared.GetCustomAttributesData());
            var getter = declared.GetMethod;
            if (getter == null || !getter.IsVirtual || (getter.Attributes & MethodAttributes.NewSlot) != 0) break;
        }
        return attributes;
    }

    IEnumerable<Dictionary<string, object?>> GetOverloads(Type type)
    {
        var name = GetDisplayName(type);
        var methodName = "Process";
        var combinator = FindAttribute(type, "Bonsai.CombinatorAttribute");
        if (combinator != null)
        {
            methodName = combinator.NamedArguments.FirstOrDefault(argument => argument.MemberName == "MethodName").TypedValue.Value as string ?? methodName;
        }

        return type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.Name == methodName && FindAttribute(method.GetCustomAttributesData(), "System.ObsoleteAttribute") == null)
            .OrderBy(method => method.GetParameters().Length)
            .Select(method =>
            {
                var parameters = method.GetParameters();
                var isSequence = GetSequenceType(method.ReturnType) != null
                    && parameters.All(parameter => GetSequenceType(parameter.ParameterType) != null);
                Type GetDisplayType(Type type) => isSequence ? GetSequenceType(type)! : type;
                var overloadMap = new Dictionary<string, object?>
                {
                    ["name"] = name,
                    ["sequence"] = isSequence ? true : null,
                    ["typeParameters"] = method.GetGenericArguments().Select(argument => (object?)argument.Name).ToList(),
                    ["parameters"] = parameters.Select(parameter => (object?)Compact(new Dictionary<string, object?>
                    {
                        ["type"] = GetTypeReference(GetDisplayType(parameter.ParameterType)),
                        ["params"] = FindAttribute(parameter.GetCustomAttributesData(), "System.ParamArrayAttribute") != null ? true : null
                    })).ToList(),
                    ["returns"] = GetTypeReference(GetDisplayType(method.ReturnType)),
                    ["constraints"] = GetConstraints(method.GetGenericArguments())
                };

                var uid = GetUid(type) + GetMemberId(method);
                var docs = GetMethodDocumentation(method);
                return Compact(new Dictionary<string, object?>
                {
                    ["uid"] = uid,
                    ["id"] = method.Name,
                    ["name"] = method.Name,
                    ["fullName"] = uid,
                    ["type"] = "method",
                    ["langs"] = new List<object?> { "csharp" },
                    ["summary"] = ToMarkdown(docs?.Element("summary")),
                    ["syntax"] = method.IsGenericMethodDefinition
                        ? new Dictionary<string, object?> { ["typeParameters"] = GetTypeParameterItems(method.GetGenericArguments(), docs) }
                        : null,
                    ["bonsai"] = new Dictionary<string, object?> { ["overload"] = Compact(overloadMap) }
                });
            });
    }

    static Type? GetSequenceType(Type type)
    {
        if (type.IsArray && type.GetArrayRank() == 1)
        {
            var elementType = GetSequenceType(type.GetElementType()!);
            return elementType?.MakeArrayType();
        }

        return type.IsGenericType && type.GetGenericTypeDefinition().FullName == "System.IObservable`1"
            ? type.GetGenericArguments()[0]
            : null;
    }

    XElement? GetMethodDocumentation(MethodInfo method)
    {
        for (var current = method; current != null; current = GetOverriddenMethod(current))
        {
            var definition = GetMethodDefinition(current);
            var docs = GetDocumentation(definition.DeclaringType!.Assembly, GetDocumentationId(definition));
            if (docs?.Element("summary") != null) return docs;
        }
        return null;
    }

    static MethodInfo? GetOverriddenMethod(MethodInfo method)
    {
        if (!method.IsVirtual || (method.Attributes & MethodAttributes.NewSlot) != 0) return null;
        var memberId = GetMemberId(method);
        for (var baseType = method.DeclaringType!.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            var overridden = baseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .FirstOrDefault(candidate => GetMemberId(candidate) == memberId);
            if (overridden != null) return overridden;
        }
        return null;
    }

    static MethodInfo GetMethodDefinition(MethodInfo method)
    {
        var declaringType = method.DeclaringType!;
        if (!declaringType.IsGenericType || declaringType.IsGenericTypeDefinition) return method;
        return declaringType.GetGenericTypeDefinition()
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .First(candidate => candidate.MetadataToken == method.MetadataToken);
    }

    static string GetDocumentationId(MethodInfo method)
    {
        return "M:" + GetDocumentationName(method.DeclaringType!) + GetMemberId(method);
    }

    static string GetMemberId(MethodInfo method)
    {
        var builder = new StringBuilder(".").Append(method.Name);
        var typeParameters = method.GetGenericArguments().Length;
        if (typeParameters > 0) builder.Append("``").Append(typeParameters);
        var parameters = method.GetParameters();
        if (parameters.Length > 0)
        {
            builder.Append('(').Append(string.Join(",", parameters.Select(parameter => GetDocumentationTypeName(parameter.ParameterType)))).Append(')');
        }
        return builder.ToString();
    }

    static string GetDocumentationTypeName(Type type)
    {
        if (type.IsGenericParameter) return (type.IsGenericMethodParameter ? "``" : "`") + type.GenericParameterPosition;
        if (type.IsByRef) return GetDocumentationTypeName(type.GetElementType()!) + "@";
        if (type.IsArray) return GetDocumentationTypeName(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition().FullName!;
            return definition[..definition.IndexOf('`')].Replace('+', '.')
                + "{" + string.Join(",", type.GetGenericArguments().Select(GetDocumentationTypeName)) + "}";
        }
        return type.FullName!.Replace('+', '.');
    }

    static string? GetSubjectRole(Type type, (int Minimum, int Maximum)? range)
    {
        if (IsSubclassOf(type, SubjectBuilderType)) return "declaration";
        if (IsSubclassOf(type, SubjectBuilderType + "`1")) return "typedDeclaration";
        if (!type.GetInterfaces().Any(candidate => candidate.FullName == RequireSubjectInterface)) return null;
        return range switch
        {
            (0, 0) => "subscribe",
            (1, 1) => "multicast",
            _ => null
        };
    }

    static (int Minimum, int Maximum)? GetArgumentRange(Type type)
    {
        for (var baseType = type; baseType != null; baseType = baseType.BaseType)
        {
            if (GetDefinitionName(baseType) is string name && ArgumentRangeBases.TryGetValue(name, out var range)) return range;
            if (baseType.GetProperty("ArgumentRange", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) != null) return null;
        }
        return null;
    }

    static string GetCategory(Type type)
    {
        var category = FindAttribute(type, "Bonsai.WorkflowElementCategoryAttribute");
        return category != null ? GetArgumentText(category.ConstructorArguments[0]) ?? "Combinator" : "Combinator";
    }

    static string? GetVisualizer(Type type)
    {
        var visualizer = FindAttribute(type, "Bonsai.TypeVisualizerAttribute");
        if (visualizer == null || visualizer.ConstructorArguments.Count == 0) return null;
        var value = visualizer.ConstructorArguments[0].Value;
        if (value is Type visualizerType) return GetTypeName(visualizerType);
        var typeName = (value as string)?.Split(',')[0].Trim();
        return typeName?[(typeName.LastIndexOf('.') + 1)..];
    }

    string GetWorkflow(Type type)
    {
        var namespaces = new List<(string Prefix, string Uri)>();
        string Qualify(Type elementType)
        {
            var (name, uri) = GetXmlType(elementType);
            if (uri == WorkflowNamespace) return name;
            var prefix = namespaces.FirstOrDefault(entry => entry.Uri == uri).Prefix;
            if (prefix == null)
            {
                prefix = GetNamespacePrefix(elementType) ?? "p" + (namespaces.Count + 1);
                namespaces.Add((prefix, uri));
            }
            return prefix + ":" + name;
        }

        string node;
        if (IsSubclassOf(type, ExpressionBuilderType))
        {
            node = $"""      <Expression xsi:type="{Qualify(type)}" />""";
        }
        else
        {
            var builderType = GetCombinatorBuilderType(type);
            var builder = builderType != null ? Qualify(builderType) : "Combinator";
            node = $"""
                      <Expression xsi:type="{builder}">
                        <Combinator xsi:type="{Qualify(type)}" />
                      </Expression>
                """;
        }

        var version = LoadAssembly("Bonsai.Core")?.GetName().Version;
        var header = new StringBuilder("<WorkflowBuilder");
        if (version != null) header.Append($" Version=\"{version.Major}.{version.Minor}.{version.Build}\"");
        header.Append("\n                 xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"");
        foreach (var (prefix, uri) in namespaces)
        {
            header.Append($"\n                 xmlns:{prefix}=\"{uri}\"");
        }
        header.Append($"\n                 xmlns=\"{WorkflowNamespace}\">");
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            {header}
              <Workflow>
                <Nodes>
            {node}
                </Nodes>
                <Edges />
              </Workflow>
            </WorkflowBuilder>
            """.ReplaceLineEndings("\n");
    }

    static (string Name, string Uri) GetXmlType(Type type)
    {
        var attribute = FindAttribute(type.GetCustomAttributesData(), "System.Xml.Serialization.XmlTypeAttribute");
        var name = attribute?.ConstructorArguments.Count > 0 ? attribute.ConstructorArguments[0].Value as string : null;
        name ??= attribute?.NamedArguments.FirstOrDefault(argument => argument.MemberName == "TypeName").TypedValue.Value as string;
        var assemblyName = type.Assembly.GetName().Name;
        var uri = assemblyName == "Bonsai.Core" && type.Namespace == "Bonsai.Expressions"
            ? WorkflowNamespace
            : $"clr-namespace:{type.Namespace};assembly={assemblyName}";
        return (name ?? type.Name, uri);
    }

    static string? GetNamespacePrefix(Type type)
    {
        return type.Assembly.GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType.FullName == "Bonsai.XmlNamespacePrefixAttribute" && attribute.ConstructorArguments.Count == 2)
            .Where(attribute => (attribute.ConstructorArguments[0].Value as string)?.Split(';')[0] == "clr-namespace:" + type.Namespace)
            .Select(attribute => attribute.ConstructorArguments[1].Value as string)
            .FirstOrDefault();
    }

    Type? GetCombinatorBuilderType(Type type)
    {
        var combinator = FindAttribute(type, "Bonsai.CombinatorAttribute");
        if (combinator == null || combinator.ConstructorArguments.Count == 0) return null;
        return combinator.ConstructorArguments[0].Value switch
        {
            Type builderType => builderType,
            string typeName when typeName.Split(',', 2) is [var name, var assembly] => LoadAssembly(assembly.Trim())?.GetType(name.Trim()),
            _ => null
        };
    }

    Assembly? LoadAssembly(string name)
    {
        try
        {
            return context.LoadFromAssemblyName(name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    XElement? GetDocumentation(Assembly assembly, string member)
    {
        var path = Path.ChangeExtension(assembly.Location, ".xml");
        if (!documentation.TryGetValue(path, out var members))
        {
            members = new Dictionary<string, XElement>(StringComparer.Ordinal);
            if (File.Exists(path))
            {
                foreach (var element in XDocument.Load(path).Descendants("member"))
                {
                    var name = (string?)element.Attribute("name");
                    if (name != null) members[name] = element;
                }
            }
            documentation.Add(path, members);
        }
        return members.GetValueOrDefault(member);
    }

    string? GetSourceUrl(Type type)
    {
        var path = type.Assembly.Location;
        if (!sourceUrls.TryGetValue(path, out var urls))
        {
            urls = ReadSourceUrls(path);
            sourceUrls.Add(path, urls);
        }
        return urls.GetValueOrDefault(type.MetadataToken);
    }

    static Dictionary<int, string> ReadSourceUrls(string path)
    {
        var urls = new Dictionary<int, string>();
        using var peReader = new PEReader(File.OpenRead(path));
        if (!peReader.TryOpenAssociatedPortablePdb(path, File.OpenRead, out var pdbProvider, out _) || pdbProvider == null)
            return urls;

        using (pdbProvider)
        {
            var pdb = pdbProvider.GetMetadataReader();
            var mappings = GetSourceLinkMappings(pdb);
            if (mappings.Count == 0) return urls;
            var metadata = peReader.GetMetadataReader();
            foreach (var typeHandle in metadata.TypeDefinitions)
            {
                var methods = metadata.GetTypeDefinition(typeHandle).GetMethods()
                    .Select(methodHandle => pdb.GetMethodDebugInformation(methodHandle))
                    .Where(method => !method.Document.IsNil)
                    .ToList();
                var documents = methods.Select(method => method.Document).Concat(GetTypeDefinitionDocuments(pdb, typeHandle));
                foreach (var document in documents)
                {
                    var url = GetSourceLinkUrl(mappings, pdb.GetString(pdb.GetDocument(document).Name));
                    if (url == null) continue;
                    var lines = methods
                        .Where(method => method.Document == document)
                        .SelectMany(method => method.GetSequencePoints())
                        .Where(point => !point.IsHidden)
                        .Select(point => point.StartLine)
                        .ToList();
                    urls[MetadataTokens.GetToken(typeHandle)] = lines.Count > 0 ? $"{url}#L{lines.Min()}" : url;
                    break;
                }
            }
        }
        return urls;
    }

    static List<SourceLinkMapping> GetSourceLinkMappings(MetadataReader pdb)
    {
        foreach (var handle in pdb.GetCustomDebugInformation(EntityHandle.ModuleDefinition))
        {
            var information = pdb.GetCustomDebugInformation(handle);
            if (pdb.GetGuid(information.Kind) != SourceLinkGuid) continue;
            using var json = JsonDocument.Parse(pdb.GetBlobBytes(information.Value));
            return json.RootElement.GetProperty("documents").EnumerateObject()
                .Select(document => new SourceLinkMapping(document.Name, document.Value.GetString() ?? string.Empty))
                .ToList();
        }
        return [];
    }

    static IEnumerable<DocumentHandle> GetTypeDefinitionDocuments(MetadataReader pdb, TypeDefinitionHandle typeHandle)
    {
        foreach (var handle in pdb.GetCustomDebugInformation(typeHandle))
        {
            var information = pdb.GetCustomDebugInformation(handle);
            if (pdb.GetGuid(information.Kind) != TypeDefinitionDocumentsGuid) continue;
            var reader = pdb.GetBlobReader(information.Value);
            while (reader.RemainingBytes > 0)
            {
                yield return MetadataTokens.DocumentHandle(reader.ReadCompressedInteger());
            }
        }
    }

    static string? GetSourceLinkUrl(List<SourceLinkMapping> mappings, string document)
    {
        foreach (var mapping in mappings)
        {
            if (mapping.Path.EndsWith('*'))
            {
                var prefix = mapping.Path[..^1];
                if (document.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return GetBrowseUrl(mapping.Url.Replace("*", document[prefix.Length..].Replace('\\', '/')));
            }
            else if (string.Equals(mapping.Path, document, StringComparison.OrdinalIgnoreCase))
            {
                return GetBrowseUrl(mapping.Url);
            }
        }
        return null;
    }

    static string GetBrowseUrl(string url)
    {
        var match = Regex.Match(url, @"^https://raw\.githubusercontent\.com/([^/]+)/([^/]+)/(.+)$");
        return match.Success ? $"https://github.com/{match.Groups[1].Value}/{match.Groups[2].Value}/blob/{match.Groups[3].Value}" : url;
    }

    record struct SourceLinkMapping(string Path, string Url);

    static string? ToMarkdown(XElement? element)
    {
        if (element == null) return null;
        var builder = new StringBuilder();
        AppendMarkdown(builder, element);
        var text = Regex.Replace(builder.ToString(), @"[ \t]*\n[ \t]*", "\n");
        text = Regex.Replace(text, @"(?<!\n)\n(?!\n)", " ");
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        return text.Length > 0 ? text : null;
    }

    static void AppendMarkdown(StringBuilder builder, XElement element)
    {
        foreach (var node in element.Nodes())
        {
            if (node is XText text)
            {
                builder.Append(text.Value);
                continue;
            }

            if (node is not XElement child) continue;
            switch (child.Name.LocalName)
            {
                case "c":
                    builder.Append('`').Append(child.Value.Trim()).Append('`');
                    break;
                case "para":
                    builder.Append("\n\n");
                    AppendMarkdown(builder, child);
                    builder.Append("\n\n");
                    break;
                case "paramref":
                case "typeparamref":
                    builder.Append('`').Append((string?)child.Attribute("name")).Append('`');
                    break;
                case "see":
                case "seealso":
                    var cref = (string?)child.Attribute("cref");
                    var href = (string?)child.Attribute("href");
                    var langword = (string?)child.Attribute("langword");
                    if (cref != null)
                    {
                        builder.Append("<xref href=\"").Append(cref.Length > 2 && cref[1] == ':' ? cref[2..] : cref).Append("\"/>");
                    }
                    else if (href != null) builder.Append('[').Append(child.Value.Length > 0 ? child.Value : href).Append("](").Append(href).Append(')');
                    else if (langword != null) builder.Append('`').Append(langword).Append('`');
                    break;
                default:
                    AppendMarkdown(builder, child);
                    break;
            }
        }
    }

    static Dictionary<string, object?> GetTypeReference(Type type)
    {
        if (type.IsByRef) return GetTypeReference(type.GetElementType()!);
        if (type.IsArray) return AppendSuffix(GetTypeReference(type.GetElementType()!), "[" + new string(',', type.GetArrayRank() - 1) + "]");
        if (type.IsGenericType && type.GetGenericTypeDefinition().FullName == "System.Nullable`1")
        {
            return AppendSuffix(GetTypeReference(type.GetGenericArguments()[0]), "?");
        }

        if (type.IsGenericType && !type.IsNested)
        {
            var definition = type.GetGenericTypeDefinition().FullName!;
            return new Dictionary<string, object?>
            {
                ["name"] = type.Name[..type.Name.IndexOf('`')],
                ["uid"] = definition,
                ["arguments"] = type.GetGenericArguments().Select(argument => (object?)GetTypeReference(argument)).ToList()
            };
        }

        return Compact(new Dictionary<string, object?>
        {
            ["name"] = GetTypeName(type),
            ["uid"] = type.IsGenericParameter || type.IsGenericType ? null : type.FullName?.Replace('+', '.'),
            ["typeParameter"] = type.IsGenericParameter ? true : null
        });
    }

    static Dictionary<string, object?> AppendSuffix(Dictionary<string, object?> reference, string suffix)
    {
        reference["suffix"] = (reference.GetValueOrDefault("suffix") as string) + suffix;
        return reference;
    }

    static string GetTypeName(Type type)
    {
        if (type.IsGenericParameter) return type.Name;
        if (type.IsByRef) return GetTypeName(type.GetElementType()!);
        if (type.IsArray) return GetTypeName(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsGenericType && type.GetGenericTypeDefinition().FullName == "System.Nullable`1")
        {
            return GetTypeName(type.GetGenericArguments()[0]) + "?";
        }
        if (type.FullName != null && Aliases.TryGetValue(type.FullName, out var alias)) return alias;

        var arguments = type.IsGenericType ? type.GetGenericArguments() : Type.EmptyTypes;
        var parts = new List<Type>();
        for (var part = type; part != null; part = part.IsNested ? part.DeclaringType : null)
        {
            parts.Insert(0, part);
        }

        var builder = new StringBuilder();
        var used = 0;
        foreach (var part in parts)
        {
            if (builder.Length > 0) builder.Append('.');
            var name = part.Name;
            var tick = name.IndexOf('`');
            builder.Append(tick >= 0 ? name[..tick] : name);
            var count = part.IsGenericType ? part.GetGenericArguments().Length - used : 0;
            if (count > 0 && used + count <= arguments.Length)
            {
                builder.Append('<').Append(string.Join(", ", arguments.Skip(used).Take(count).Select(GetTypeName))).Append('>');
                used += count;
            }
        }
        return builder.ToString();
    }

    static string GetUid(Type type)
    {
        return type.FullName!.Replace('+', '.');
    }

    static string GetDocumentationName(Type type)
    {
        var definition = type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;
        return definition.FullName!.Replace('+', '.');
    }

    static string GetDisplayName(Type type)
    {
        var displayName = FindAttribute(type, "System.ComponentModel.DisplayNameAttribute");
        if (displayName != null) return GetString(displayName) ?? string.Empty;
        var tick = type.Name.IndexOf('`');
        var name = tick >= 0 ? type.Name[..tick] : type.Name;
        if (!IsToolboxOperator(type) || !IsSubclassOf(type, ExpressionBuilderType)) return name;
        var suffix = name.LastIndexOf("Builder", StringComparison.Ordinal);
        return suffix >= 0 ? name[..suffix] : name;
    }

    static string GetTitle(Type type)
    {
        return type.ContainsGenericParameters ? GetTypeName(type) : GetDisplayName(type);
    }

    static string? GetDefaultValue(CustomAttributeData? attribute)
    {
        if (attribute == null) return null;
        var arguments = attribute.ConstructorArguments;
        return arguments.Count == 1 ? GetArgumentText(arguments[0]) ?? "null" : GetArgumentText(arguments[^1]);
    }

    static Dictionary<string, object?>? GetRange(CustomAttributeData? attribute)
    {
        if (attribute == null || attribute.ConstructorArguments.Count != 2) return null;
        var range = Compact(new Dictionary<string, object?>
        {
            ["minimum"] = GetBound(attribute.ConstructorArguments[0]),
            ["maximum"] = GetBound(attribute.ConstructorArguments[1])
        });
        return range.Count > 0 ? range : null;
    }

    static string? GetBound(CustomAttributeTypedArgument argument)
    {
        return argument.Value switch
        {
            int value when value is int.MinValue or int.MaxValue => null,
            long value when value is long.MinValue or long.MaxValue => null,
            float value when value is float.MinValue or float.MaxValue || float.IsInfinity(value) => null,
            double value when value is double.MinValue or double.MaxValue || double.IsInfinity(value) => null,
            decimal value when value == decimal.MinValue || value == decimal.MaxValue => null,
            _ => GetArgumentText(argument)
        };
    }

    static Dictionary<string, object?>? GetPrecision(CustomAttributeData? attribute)
    {
        if (attribute == null || attribute.ConstructorArguments.Count != 2) return null;
        return new Dictionary<string, object?>
        {
            ["decimalPlaces"] = GetArgumentText(attribute.ConstructorArguments[0]),
            ["increment"] = GetArgumentText(attribute.ConstructorArguments[1])
        };
    }

    static string? GetString(CustomAttributeData? attribute)
    {
        return attribute?.ConstructorArguments.Count > 0 ? attribute.ConstructorArguments[0].Value as string : null;
    }

    static string? GetArgumentText(CustomAttributeTypedArgument argument)
    {
        var value = argument.Value;
        if (argument.ArgumentType.IsEnum)
        {
            var number = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            var field = argument.ArgumentType.GetFields(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(field => Convert.ToInt64(field.GetRawConstantValue(), CultureInfo.InvariantCulture) == number);
            return field?.Name ?? number.ToString(CultureInfo.InvariantCulture);
        }

        return value switch
        {
            null => null,
            bool flag => flag ? "true" : "false",
            Type type => GetTypeName(type),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()
        };
    }

    static CustomAttributeData? FindAttribute(Type type, string fullName)
    {
        for (var baseType = type; baseType != null; baseType = baseType.BaseType)
        {
            var match = FindAttribute(baseType.GetCustomAttributesData(), fullName);
            if (match != null) return match;
        }
        return null;
    }

    static CustomAttributeData? FindAttribute(IEnumerable<CustomAttributeData> attributes, string fullName)
    {
        return attributes.FirstOrDefault(attribute => attribute.AttributeType.FullName == fullName);
    }

    static bool IsSubclassOf(Type type, string fullName)
    {
        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (GetDefinitionName(baseType) == fullName) return true;
        }
        return false;
    }

    static string? GetDefinitionName(Type type)
    {
        return (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName;
    }

    static Dictionary<string, object?> Compact(Dictionary<string, object?> map)
    {
        return map.Where(entry => entry.Value is not null and not "" and not System.Collections.ICollection { Count: 0 })
            .ToDictionary(entry => entry.Key, entry => entry.Value);
    }
}

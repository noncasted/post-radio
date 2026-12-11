using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Generators
{
    // Generates StatesLookup (table / state / key of every grain state) and GeneratedStatesRegistration
    // (GrainStateInfo list for IGrainStatesRegistry) into a host assembly only: the project opts in with the
    // MSBuild property StatesLookupNamespace (the namespace of the generated classes). Other projects that
    // reference the generator get nothing, so the public generated types never collide (no CS0436).
    //
    // States are collected from the attributes GrainState / GrainEventState:
    // - in the host's own sources through ForAttributeWithMetadataName (incremental per syntax node);
    // - in referenced assemblies by a symbol walk limited to the assemblies that reference the attribute
    //   assemblies (framework and package assemblies are skipped).
    // The collected entries are value-equal, so the source is regenerated only when a state changes.
    [Generator]
    public class StatesLookupGenerator : IIncrementalGenerator
    {
        public const string NamespaceProperty = "build_property.StatesLookupNamespace";

        private const string GrainStateAttribute = "Common.GrainStateAttribute";
        private const string GrainEventStateAttribute = "Common.GrainEventStateAttribute";

        private static readonly string[] _attributeNames =
        {
            GrainStateAttribute,
            GrainEventStateAttribute
        };

        private static readonly DiagnosticDescriptor _noAttributes = new(
            "PDGEN001",
            "Grain state attributes are not referenced",
            "StatesLookupNamespace is set, but none of the grain state attributes ({0}) is referenced by the project",
            "Generators",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var targetNamespace = context.AnalyzerConfigOptionsProvider
                                         .Select(static (provider, _) => ReadOption(provider, NamespaceProperty));

            var own = Own(context, GrainStateAttribute)
                      .Combine(Own(context, GrainEventStateAttribute))
                      .Select(static (pair, _) => new EquatableArray<GrainStateEntry>(pair.Left.Concat(pair.Right)));

            var referenced = targetNamespace
                             .Combine(context.CompilationProvider)
                             .Select(static (pair, ct) => pair.Left.Length == 0
                                 ? ReferencedStates.Empty
                                 : CollectReferenced(pair.Right, ct));

            var input = own.Combine(referenced).Combine(targetNamespace);

            context.RegisterSourceOutput(input, static (spc, pair) => {
                var ns = pair.Right;

                if (ns.Length == 0)
                    return;

                var ownEntries = pair.Left.Left;
                var referencedStates = pair.Left.Right;

                if (referencedStates.HasAttributes == false && ownEntries.Count == 0)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(_noAttributes, Location.None,
                        string.Join(", ", _attributeNames)));
                    return;
                }

                // Own states first, then the referenced assemblies in the order of the references.
                var entries = ownEntries.OrderBy(e => e.FullTypeName, StringComparer.Ordinal)
                                        .Concat(referencedStates.Entries)
                                        .ToList();

                if (entries.Count == 0)
                    return;

                spc.AddSource("StatesLookup.g.cs", SourceText.From(GenerateStatesLookup(ns, entries), Encoding.UTF8));

                spc.AddSource("GeneratedStatesRegistration.g.cs",
                    SourceText.From(GenerateRegistration(ns, entries), Encoding.UTF8));
            });
        }

        private static IncrementalValueProvider<EquatableArray<GrainStateEntry>> Own(
            IncrementalGeneratorInitializationContext context,
            string attributeName)
        {
            return context.SyntaxProvider
                          .ForAttributeWithMetadataName(
                              attributeName,
                              static (_, _) => true,
                              static (ctx, _) => {
                                  var type = (INamedTypeSymbol)ctx.TargetSymbol;
                                  var result = new List<GrainStateEntry>();

                                  foreach (var attribute in ctx.Attributes)
                                  {
                                      var entry = TryCreateEntry(type, attribute);

                                      if (entry != null)
                                          result.Add(entry);
                                  }

                                  return new EquatableArray<GrainStateEntry>(result);
                              })
                          .Collect()
                          .Select(static (arrays, _) => new EquatableArray<GrainStateEntry>(arrays.SelectMany(a => a)));
        }

        private static string ReadOption(Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptionsProvider provider,
            string name)
        {
            return provider.GlobalOptions.TryGetValue(name, out var value) ? value.Trim() : string.Empty;
        }

        private static ReferencedStates CollectReferenced(Compilation compilation, CancellationToken ct)
        {
            var attributeSymbols = new List<INamedTypeSymbol>();

            foreach (var name in _attributeNames)
            {
                var symbol = compilation.GetTypeByMetadataName(name);

                if (symbol != null)
                    attributeSymbols.Add(symbol);
            }

            if (attributeSymbols.Count == 0)
                return ReferencedStates.Empty;

            var attributeAssemblies = attributeSymbols.Select(s => s.ContainingAssembly).ToList();
            var results = new List<GrainStateEntry>();

            foreach (var reference in compilation.References)
            {
                ct.ThrowIfCancellationRequested();

                if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
                    continue;

                if (CanDeclareStates(assembly, attributeAssemblies) == false)
                    continue;

                VisitNamespace(assembly.GlobalNamespace, attributeSymbols, results);
            }

            return new ReferencedStates(true, new EquatableArray<GrainStateEntry>(results));
        }

        // Only an assembly that is or references an attribute assembly can have the attributes on its types.
        private static bool CanDeclareStates(IAssemblySymbol assembly, List<IAssemblySymbol> attributeAssemblies)
        {
            foreach (var attributeAssembly in attributeAssemblies)
            {
                if (SymbolEqualityComparer.Default.Equals(assembly, attributeAssembly))
                    return true;

                foreach (var module in assembly.Modules)
                {
                    foreach (var referenced in module.ReferencedAssemblySymbols)
                    {
                        if (SymbolEqualityComparer.Default.Equals(referenced, attributeAssembly))
                            return true;
                    }
                }
            }

            return false;
        }

        private static void VisitNamespace(
            INamespaceSymbol ns,
            List<INamedTypeSymbol> attributeSymbols,
            List<GrainStateEntry> results)
        {
            foreach (var type in ns.GetTypeMembers())
            {
                VisitType(type, attributeSymbols, results);
            }

            foreach (var childNs in ns.GetNamespaceMembers())
            {
                VisitNamespace(childNs, attributeSymbols, results);
            }
        }

        private static void VisitType(
            INamedTypeSymbol type,
            List<INamedTypeSymbol> attributeSymbols,
            List<GrainStateEntry> results)
        {
            foreach (var attr in type.GetAttributes())
            {
                if (attr.AttributeClass == null)
                    continue;

                var matched = false;

                foreach (var attributeSymbol in attributeSymbols)
                {
                    if (SymbolEqualityComparer.Default.Equals(attr.AttributeClass, attributeSymbol))
                    {
                        matched = true;
                        break;
                    }
                }

                if (matched == false)
                    continue;

                var entry = TryCreateEntry(type, attr);

                if (entry != null)
                    results.Add(entry);
            }

            foreach (var nested in type.GetTypeMembers())
            {
                VisitType(nested, attributeSymbols, results);
            }
        }

        private static GrainStateEntry? TryCreateEntry(INamedTypeSymbol type, AttributeData attr)
        {
            var isEventState = attr.AttributeClass!.Name == "GrainEventStateAttribute";

            var tableName = string.Empty;
            var stateName = string.Empty;
            var lookupName = string.Empty;
            var keyType = "Guid";
            var hasStateName = false;
            var hasLookupName = false;

            foreach (var namedArg in attr.NamedArguments)
            {
                if (!isEventState && namedArg.Key == "Table")
                {
                    tableName = (namedArg.Value.Value as string) ?? string.Empty;
                }
                else if (namedArg.Key == "State")
                {
                    stateName = (namedArg.Value.Value as string) ?? string.Empty;
                    hasStateName = true;
                }
                else if (namedArg.Key == "Lookup")
                {
                    lookupName = (namedArg.Value.Value as string) ?? string.Empty;
                    hasLookupName = true;
                }
                else if (namedArg.Key == "Key")
                {
                    if (namedArg.Value.Value is int intVal)
                    {
                        if (intVal == 100)
                            keyType = "Integer";
                        else if (intVal == 200)
                            keyType = "String";
                        else if (intVal == 300)
                            keyType = "Guid";
                        else if (intVal == 400)
                            keyType = "IntegerAndString";
                        else if (intVal == 500)
                            keyType = "GuidAndString";
                    }
                }
            }

            if (!hasStateName || !hasLookupName)
                return null;

            // For event state types, derive the Marten snapshot table name
            if (isEventState)
                tableName = $"mt_doc_{type.Name.ToLowerInvariant()}";

            if (string.IsNullOrEmpty(tableName))
                return null;

            var fullTypeName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return new GrainStateEntry(fullTypeName, tableName, stateName, keyType, lookupName, isEventState);
        }

        public static string GenerateStatesLookup(string ns, IReadOnlyList<GrainStateEntry> entries)
        {
            var seen = new HashSet<string>();
            var deduped = new List<GrainStateEntry>();

            foreach (var entry in entries)
            {
                if (seen.Add(entry.LookupName))
                    deduped.Add(entry);
            }

            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine();
            sb.AppendLine("namespace " + ns + ";");
            sb.AppendLine();
            sb.AppendLine("public static partial class StatesLookup {");
            sb.AppendLine("    public class Info {");
            sb.AppendLine("        public required string TableName { get; init; }");
            sb.AppendLine("        public required string StateName { get; init; }");
            sb.AppendLine("        public required string TypeName { get; init; }");
            sb.AppendLine("        public required global::System.Type Type { get; init; }");
            sb.AppendLine("        public required global::Shared.GrainKeyType KeyType { get; init; }");
            sb.AppendLine("        public required bool IsEventState { get; init; }");
            sb.AppendLine("    }");
            sb.AppendLine();

            foreach (var entry in deduped)
            {
                sb.AppendLine("    public static readonly Info " + entry.LookupName + " = new() {");
                sb.AppendLine("        TableName = \"" + entry.TableName + "\",");
                sb.AppendLine("        StateName = \"" + entry.StateName + "\",");
                sb.AppendLine("        TypeName = \"" + entry.FullTypeName.Replace("global::", "") + "\",");
                sb.AppendLine("        Type = typeof(" + entry.FullTypeName + "),");
                sb.AppendLine("        KeyType = global::Shared.GrainKeyType." + entry.KeyType + ",");
                sb.AppendLine("        IsEventState = " + entry.IsEventState.ToString().ToLowerInvariant());
                sb.AppendLine("    };");
                sb.AppendLine();
            }

            sb.AppendLine("    public static IReadOnlyList<Info> All =>");
            sb.AppendLine("    [");

            foreach (var entry in deduped)
            {
                sb.AppendLine("        " + entry.LookupName + ",");
            }

            sb.AppendLine("    ];");
            sb.AppendLine("}");

            return sb.ToString();
        }

        public static string GenerateRegistration(string ns, IReadOnlyList<GrainStateEntry> entries)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("using System.Collections.Generic;");
            sb.AppendLine();
            sb.AppendLine("namespace " + ns + ";");
            sb.AppendLine();
            sb.AppendLine("public static class GeneratedStatesRegistration {");
            sb.AppendLine("    public static void AddAllStates(List<global::Infrastructure.State.GrainStateInfo> states) {");

            foreach (var entry in entries)
            {
                sb.AppendLine("        states.Add(new global::Infrastructure.State.GrainStateInfo {");
                sb.AppendLine("            TableName = \"" + entry.TableName + "\",");
                sb.AppendLine("            KeyType = global::Shared.GrainKeyType." + entry.KeyType + ",");
                sb.AppendLine("            Type = typeof(" + entry.FullTypeName + "),");
                sb.AppendLine("            Name = \"" + entry.StateName + "\"");
                sb.AppendLine("        });");
            }

            sb.AppendLine("    }");
            sb.AppendLine("}");

            return sb.ToString();
        }

        private sealed class ReferencedStates : IEquatable<ReferencedStates>
        {
            public static readonly ReferencedStates Empty = new(false, new EquatableArray<GrainStateEntry>(
                Array.Empty<GrainStateEntry>()));

            public ReferencedStates(bool hasAttributes, EquatableArray<GrainStateEntry> entries)
            {
                HasAttributes = hasAttributes;
                Entries = entries;
            }

            public bool HasAttributes { get; }
            public EquatableArray<GrainStateEntry> Entries { get; }

            public bool Equals(ReferencedStates? other)
            {
                return other != null && HasAttributes == other.HasAttributes && Entries.Equals(other.Entries);
            }

            public override bool Equals(object? obj) => Equals(obj as ReferencedStates);
            public override int GetHashCode() => Entries.GetHashCode() * 2 + (HasAttributes ? 1 : 0);
        }

        public sealed class GrainStateEntry : IEquatable<GrainStateEntry>
        {
            public GrainStateEntry(
                string fullTypeName,
                string tableName,
                string stateName,
                string keyType,
                string lookupName,
                bool isEventState)
            {
                FullTypeName = fullTypeName;
                TableName = tableName;
                StateName = stateName;
                KeyType = keyType;
                LookupName = lookupName;
                IsEventState = isEventState;
            }

            public string FullTypeName { get; }
            public string TableName { get; }
            public string StateName { get; }
            public string KeyType { get; }
            public string LookupName { get; }
            public bool IsEventState { get; }

            public bool Equals(GrainStateEntry? other)
            {
                return other != null &&
                       FullTypeName == other.FullTypeName &&
                       TableName == other.TableName &&
                       StateName == other.StateName &&
                       KeyType == other.KeyType &&
                       LookupName == other.LookupName &&
                       IsEventState == other.IsEventState;
            }

            public override bool Equals(object? obj) => Equals(obj as GrainStateEntry);

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = FullTypeName.GetHashCode();
                    hash = hash * 31 + TableName.GetHashCode();
                    hash = hash * 31 + StateName.GetHashCode();
                    hash = hash * 31 + LookupName.GetHashCode();
                    return hash;
                }
            }
        }
    }
}

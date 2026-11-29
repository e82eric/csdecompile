using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using ICSharpCode.Decompiler.Util;

namespace CsDecompileLib.IlSpy
{
    public class AnalyzerScope
    {
        private readonly AssemblyResolverFactory _assemblyResolverFactory;
        private readonly IDecompileWorkspace _workspace;

        public AnalyzerScope(
            AssemblyResolverFactory assemblyResolverFactory,
            IDecompileWorkspace workspace)
        {
            _workspace = workspace;
            _assemblyResolverFactory = assemblyResolverFactory;
        }

        private IEnumerable<MetadataFile> GetModulesInScope(IEntity entity, byte[]? namedArgument)
        {
            Accessibility effectiveAccessibility;
            ITypeDefinition typeScope;
            if (entity is ITypeDefinition type)
            {
                typeScope = type;
                effectiveAccessibility = DetermineEffectiveAccessibility(typeScope);
            }
            else
            {
                typeScope = entity.DeclaringTypeDefinition;
                effectiveAccessibility = DetermineEffectiveAccessibility(typeScope, entity.Accessibility);
            }
            
            var isLocal = effectiveAccessibility.LessThanOrEqual(Accessibility.Private);
            
            if (isLocal)
                return new[] { typeScope.ParentModule.MetadataFile };

            if (effectiveAccessibility.LessThanOrEqual(Accessibility.Internal))
                return GetModuleAndAnyFriends(typeScope, namedArgument);

            var result = GetReferencingModules(typeScope.ParentModule.MetadataFile, typeScope, namedArgument);
            return result;
        }
        
        private void GetReferencingModules(
            MetadataFile pefile,
            string typeScopeNamespace,
            string reflectionTypeScopeName,
            List<MetadataFile> result,
            HashSet<string> alreadyChecked,
            IAssemblyResolver assemblyResolver,
            byte[]? namedArgument)
        {
            var uniqueness = GetPeFileUniqueness(pefile);
            if (!alreadyChecked.Contains(uniqueness))
            {
                alreadyChecked.Add(uniqueness);
                var moduleReferencesScopeType = ModuleMayUseScopeType(pefile.Metadata, reflectionTypeScopeName, typeScopeNamespace, namedArgument);
                if (moduleReferencesScopeType)
                {
                    //THe GetAwaiter.GetResult should be ok here since it will only be async once in applications runtime.
                    //TODO: Better way to do this
                    var projectAssemblises = _workspace.GetProjectCompilations()
                        .Select(r => r.AssemblyName);
                    if (!projectAssemblises.Contains(pefile.Name))
                    {
                        result.Add(pefile);
                    }
                }

                foreach (var assemblyReference in pefile.AssemblyReferences)
                {
                    var resolved = assemblyResolver.Resolve(assemblyReference);
                    if (resolved != null)
                    {
                        GetReferencingModules(
                            resolved,
                            typeScopeNamespace,
                            reflectionTypeScopeName,
                            result,
                            alreadyChecked,
                            assemblyResolver,
                            namedArgument);
                    }
                }
            }
        }

        private static string GetPeFileUniqueness(MetadataFile resolved)
        {
            var uniqueness = resolved.FullName + "|" + resolved.Metadata.MetadataVersion;
            return uniqueness;
        }

        private (ITypeDefinition, Accessibility) DetermineEffectiveAccessibility(IEntity entity)
        {
            Accessibility effectiveAccessibility;
            ITypeDefinition typeScope;
            if (entity is ITypeDefinition type)
            {
                typeScope = type;
                effectiveAccessibility = DetermineEffectiveAccessibility(typeScope);
            }
            else
            {
                typeScope = entity.DeclaringTypeDefinition;
                effectiveAccessibility = DetermineEffectiveAccessibility(typeScope, entity.Accessibility);
            }

            return (typeScope, effectiveAccessibility);
        }

        // attributeNamedArgument: the name of the entity when it is a field or property that can be
        // set as a named argument of an attribute deriving from its type, see ModuleMayUseScopeType
        public IEnumerable<ITypeDefinition> GetTypesInScope(IEntity entity, string? attributeNamedArgument = null)
        {
            var (typeScope, effectiveAccessibility) = DetermineEffectiveAccessibility(entity);
            var isLocal = effectiveAccessibility.LessThanOrEqual(Accessibility.Private);
            
            if (isLocal)
            {
                var result = new List<ITypeDefinition>();
                foreach (var type in TreeTraversal.PreOrder(typeScope, t => t.NestedTypes))
                {
                    result.Add(type);
                    if (type.DeclaringType != null)
                    {
                        var typeDefinition = type.DeclaringType.GetDefinition();
                        if (typeDefinition != null)
                        {
                            result.Add(typeDefinition);
                        }
                    }
                }

                return result;
            }
            else
            {
                var result = new List<ITypeDefinition>();
                var modulesInScope = GetModulesInScope(typeScope, GetNamedArgumentBytes(attributeNamedArgument));
                foreach (var module in modulesInScope)
                {
                    var assemblyResolver = _assemblyResolverFactory.GetAssemblyResolver(module);
                    var typeSystem = new DecompilerTypeSystem(module, assemblyResolver);
                    foreach (var type in typeSystem.MainModule.TypeDefinitions)
                    {
                        result.Add(type);
                    }
                }

                return result;
            }
        }

        static Accessibility DetermineEffectiveAccessibility(ITypeDefinition typeScope, Accessibility memberAccessibility = Accessibility.Public)
        {
            Accessibility accessibility = memberAccessibility;
            while (typeScope.DeclaringTypeDefinition != null && !accessibility.LessThanOrEqual(Accessibility.Private))
            {
                accessibility = accessibility.Intersect(typeScope.Accessibility);
                typeScope = typeScope.DeclaringTypeDefinition;
            }
            // Once we reach a private entity, we leave the loop with typeScope set to the class that
            // contains the private entity = the scope that needs to be searched.
            // Otherwise (if we don't find a private entity) we return the top-level class.
            return accessibility;
        }

        private IEnumerable<MetadataFile> GetReferencingModules(MetadataFile self, ITypeDefinition typeScope, byte[]? namedArgument)
        {
            var result = new List<MetadataFile>();
            var alreadyChecked = new HashSet<string>();
            //This feels like a hack but we already know that we are going to want to search the assembly that the type belongs to
            result.Add(self);
            var selfUniqueness = GetPeFileUniqueness(self);
            alreadyChecked.Add(selfUniqueness);
            
            var topLevelType = GetTopLevelType(typeScope);

            var projectPeFiles = _workspace.GetAssemblies();
            foreach (var projectAssembly in projectPeFiles)
            {
                var resolver = _assemblyResolverFactory.GetAssemblyResolver(projectAssembly);
                GetReferencingModules(
                    projectAssembly,
                    topLevelType.Namespace,
                    topLevelType.MetadataName,
                    result,
                    alreadyChecked,
                    resolver,
                    namedArgument);
            }

            return result;
        }

        private IEnumerable<MetadataFile> GetModuleAndAnyFriends(ITypeDefinition typeScope, byte[]? namedArgument)
        {
            var result = new List<MetadataFile>();
            
            var self = typeScope.ParentModule.MetadataFile;
            result.Add(self);

            var typeProvider = MetadataExtensions.MinimalAttributeTypeProvider;
            var attributes = self.Metadata.CustomAttributes.Select(h => self.Metadata.GetCustomAttribute(h))
                .Where(ca => ca.GetAttributeType(self.Metadata).GetFullTypeName(self.Metadata).ToString() == "System.Runtime.CompilerServices.InternalsVisibleToAttribute");
            var friendAssemblies = new HashSet<string>();
            foreach (var attribute in attributes)
            {
                string assemblyName = attribute.DecodeValue(typeProvider).FixedArguments[0].Value as string;
                assemblyName = assemblyName.Split(',')[0]; // strip off any public key info
                friendAssemblies.Add(assemblyName);
            }

            if (friendAssemblies.Count > 0)
            {
                var topLevelType = GetTopLevelType(typeScope);
                IEnumerable<PEFile> modules = _workspace.GetAssemblies();

                foreach (var module in modules)
                {
                    if (friendAssemblies.Contains(module.Name))
                    {
                        if (ModuleMayUseScopeType(module.Metadata, topLevelType.MetadataName, topLevelType.Namespace, namedArgument))
                            result.Add(module);
                    }
                }
            }

            return result;
        }

        //A reference to a nested type has no namespace of its own; it hangs off a reference to its outermost type,
        //so that is the reference every module using the type (or one of its members) is guaranteed to have.
        private static ITypeDefinition GetTopLevelType(ITypeDefinition type)
        {
            while (type.DeclaringTypeDefinition != null)
            {
                type = type.DeclaringTypeDefinition;
            }

            return type;
        }

        // A module that uses a type or one of its members has a reference to the type. The exception
        // is a named argument of an attribute, [Derived(Name = "x")] where Name is declared by a base
        // class of DerivedAttribute: the module only references DerivedAttribute and stores the
        // name of the member, so that name is looked for as well.
        private bool ModuleMayUseScopeType(
            MetadataReader metadata,
            string typeScopeName,
            string typeScopeNamespace,
            byte[]? namedArgument)
        {
            if (ModuleReferencesScopeType(metadata, typeScopeName, typeScopeNamespace))
            {
                return true;
            }

            return namedArgument != null && ModuleHasAttributeContaining(metadata, namedArgument);
        }

        // The name of a named argument as it is stored in an attribute: its length, then the name
        private static byte[]? GetNamedArgumentBytes(string? name)
        {
            if (name == null)
            {
                return null;
            }

            var builder = new BlobBuilder();
            builder.WriteSerializedString(name);
            return builder.ToArray();
        }

        // Can be true for an attribute that doesn't have the named argument, when the same bytes are
        // part of another value. The types of such a module are looked at and nothing is found.
        private static bool ModuleHasAttributeContaining(MetadataReader metadata, byte[] namedArgument)
        {
            foreach (var handle in metadata.CustomAttributes)
            {
                var value = metadata.GetCustomAttribute(handle).Value;
                if (value.IsNil)
                {
                    continue;
                }

                if (metadata.GetBlobBytes(value).AsSpan().IndexOf(namedArgument) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        bool ModuleReferencesScopeType(MetadataReader metadata, string typeScopeName, string typeScopeNamespace)
        {
            bool hasRef = false;
            foreach (var h in metadata.TypeReferences)
            {
                var typeRef = metadata.GetTypeReference(h);
                if (metadata.StringComparer.Equals(typeRef.Name, typeScopeName) && metadata.StringComparer.Equals(typeRef.Namespace, typeScopeNamespace))
                {
                    hasRef = true;
                    break;
                }
            }
            return hasRef;
        }
    }
}

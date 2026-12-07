using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using HandMod;

// Two kinds of checks, neither of which needs the game:
//  1. the handedness rules;
//  2. that every game member HandMod.dll binds to is one Casualties: Together binds to as well.
//     Together is compiled against the real game, so that proves the names and types in
//     stubs/Assembly-CSharp are the real ones.
internal static class Program
{
    private static int _failed;

    private static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : FindRoot();

        Rules();
        Table();
        GameReferences(Path.Combine(root, "bin", "Release", "HandMod.dll"), Path.Combine(root, "lib", "Together", "CasualtiesMP.dll"));

        Console.WriteLine(_failed == 0 ? "All checks passed." : $"{_failed} check(s) FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Rules()
    {
        // The front arm (main hand slot) stays near only while it is the dominant arm's side.
        Check("right-handed facing right keeps stock order", !HandLogic.ShouldSwapArms(facingRight: true, leftHanded: false));
        Check("right-handed facing left swaps", HandLogic.ShouldSwapArms(facingRight: false, leftHanded: false));
        Check("left-handed facing right swaps (main hand far)", HandLogic.ShouldSwapArms(facingRight: true, leftHanded: true));
        Check("left-handed facing left keeps stock order (main hand near)", !HandLogic.ShouldSwapArms(facingRight: false, leftHanded: true));

        Check("minigame: right-handed slot 0 is stock +1", HandLogic.MinigameHandSign(0, false) == 1f);
        Check("minigame: right-handed slot 1 is stock -1", HandLogic.MinigameHandSign(1, false) == -1f);
        Check("minigame: left-handed slot 0 is mirrored", HandLogic.MinigameHandSign(0, true) == -1f);
        Check("minigame: left-handed slot 1 is mirrored", HandLogic.MinigameHandSign(1, true) == 1f);

        Check("sorting order clamps high", HandLogic.ClampSortingOrder(40000) == short.MaxValue);
        Check("sorting order clamps low", HandLogic.ClampSortingOrder(-40000) == short.MinValue);
        Check("sorting order passes through", HandLogic.ClampSortingOrder(-21) == -21);
    }

    private static void Table()
    {
        var table = new HandTable();
        Check("unknown player is right-handed", !table.IsLeftHanded(7));
        Check("first report counts as a change", table.Set(7, false));
        Check("same report again is no change", !table.Set(7, false));
        Check("switching hand is a change", table.Set(7, true) && table.IsLeftHanded(7));
        table.Remove(7);
        Check("a player who left is forgotten", !table.IsLeftHanded(7) && table.Count == 0);
        table.Set(1, true);
        table.Clear();
        Check("clear empties the table", table.Count == 0);
    }

    private static void GameReferences(string modPath, string togetherPath)
    {
        if (!File.Exists(modPath) || !File.Exists(togetherPath))
        {
            Console.WriteLine($"SKIP game reference check: needs {modPath} and {togetherPath}");
            return;
        }

        HashSet<string> real = Members(togetherPath, "Assembly-CSharp", out List<string> togetherTypes);
        HashSet<string> used = Members(modPath, "Assembly-CSharp", out _);
        Check("the mod binds to game members at all", used.Count > 0);
        foreach (string member in used.OrderBy(m => m, StringComparer.Ordinal))
            Check("game member exists: " + member, real.Contains(member));

        // Reached by name at runtime, so the compiler never saw these.
        Check("Together still has MinigameMPManager.MinigameRemotePeerHand with plr, handTransform, Update",
            new[] { "F plr", "F handTransform", "M Update" }.All(m => togetherTypes.Contains("MinigameMPManager/MinigameRemotePeerHand :: " + m)));
    }

    /// <summary>
    /// "Type :: F fieldType name" and "Type :: M returnType name(params)" for each member the
    /// assembly references in the given other assembly, plus "Outer/Nested :: F|M name" for
    /// everything it defines itself.
    /// </summary>
    private static HashSet<string> Members(string path, string referencedAssembly, out List<string> defined)
    {
        using var pe = new PEReader(File.OpenRead(path));
        MetadataReader md = pe.GetMetadataReader();
        var names = new Names(md);
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (MemberReferenceHandle handle in md.MemberReferences)
        {
            MemberReference member = md.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference)
                continue;
            string type = names.TypeReference((TypeReferenceHandle)member.Parent, out string scope);
            if (scope != referencedAssembly)
                continue;

            string name = md.GetString(member.Name);
            if (member.GetKind() == MemberReferenceKind.Field)
            {
                result.Add($"{type} :: F {member.DecodeFieldSignature(names, null)} {name}");
            }
            else
            {
                MethodSignature<string> signature = member.DecodeMethodSignature(names, null);
                result.Add($"{type} :: M {signature.ReturnType} {name}({string.Join(", ", signature.ParameterTypes)})");
            }
        }

        defined = new List<string>();
        foreach (TypeDefinitionHandle handle in md.TypeDefinitions)
        {
            TypeDefinition type = md.GetTypeDefinition(handle);
            string name = md.GetString(type.Name);
            if (!type.GetDeclaringType().IsNil)
                name = md.GetString(md.GetTypeDefinition(type.GetDeclaringType()).Name) + "/" + name;
            foreach (FieldDefinitionHandle field in type.GetFields())
                defined.Add($"{name} :: F {md.GetString(md.GetFieldDefinition(field).Name)}");
            foreach (MethodDefinitionHandle method in type.GetMethods())
                defined.Add($"{name} :: M {md.GetString(md.GetMethodDefinition(method).Name)}");
        }

        return result;
    }

    private sealed class Names : ISignatureTypeProvider<string, object>
    {
        private readonly MetadataReader _md;

        public Names(MetadataReader md) => _md = md;

        public string TypeReference(TypeReferenceHandle handle, out string scope)
        {
            TypeReference type = _md.GetTypeReference(handle);
            string ns = _md.GetString(type.Namespace), name = _md.GetString(type.Name);
            scope = "?";
            if (type.ResolutionScope.Kind == HandleKind.AssemblyReference)
                scope = _md.GetString(_md.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name);
            else if (type.ResolutionScope.Kind == HandleKind.TypeReference)
                return TypeReference((TypeReferenceHandle)type.ResolutionScope, out scope) + "/" + name;
            return ns.Length > 0 ? ns + "." + name : name;
        }

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
        public string GetByReferenceType(string elementType) => "ref " + elementType;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
        public string GetGenericMethodParameter(object genericContext, int index) => "!!" + index;
        public string GetGenericTypeParameter(object genericContext, int index) => "!" + index;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetPinnedType(string elementType) => elementType;
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => reader.GetString(reader.GetTypeDefinition(handle).Name);
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => TypeReference(handle, out _);
        public string GetTypeFromSpecification(MetadataReader reader, object genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }

    private static void Check(string what, bool ok)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok)
            _failed++;
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HandMod.csproj")))
                return dir.FullName;
        }

        return Directory.GetCurrentDirectory();
    }
}

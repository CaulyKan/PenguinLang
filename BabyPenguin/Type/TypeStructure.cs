using BabyPenguin.VirtualMachine;

namespace BabyPenguin.Type
{
    /// <summary>
    /// Structural type-node equality that is insensitive to mutability flavors
    /// ANYWHERE — the top-level mutability of an IType is not part of its node,
    /// and the generic-argument ITypes each carry their own flavor. The implicit
    /// cast checks use this so that `Foo&lt;!mut i64&gt;` and `Foo&lt;mut i64&gt;`
    /// (and `Foo&lt;i64&gt;`) all compare as the same type structure, matching
    /// EmperorPenguin's semantics where generic-argument mutability never
    /// participates in interface-implementation matching.
    /// The STRUCTURE check stays flavor-blind; whether the flavors may differ
    /// is decided separately by <see cref="TypeArgsMutabilityCompatible"/> (the
    /// same-structure branch of IType.CanImplicitlyCastTo).
    /// </summary>
    public static class TypeStructure
    {
        /// <summary>Base name of a node's FullName with its generic suffix cut
        /// (the namespace-qualified name itself never contains '&lt;').</summary>
        private static string BaseName(ITypeNode node)
        {
            var n = node.FullName();
            var cut = n.IndexOf('<');
            return cut < 0 ? n : n[..cut];
        }

        /// <summary>Strips the "mut " / "!mut " flavor an IType's FullName may
        /// carry, so flavor-only differences do not disturb arg comparisons.</summary>
        private static string WithoutFlavor(IType t)
        {
            var n = t.FullName();
            if (n.StartsWith("!mut ")) return n["!mut ".Length..];
            if (n.StartsWith("mut ")) return n["mut ".Length..];
            return n;
        }

        public static bool SameType(IType? a, IType? b)
        {
            if (a == null || b == null) return false;
            return SameNode(a.TypeNode, b.TypeNode);
        }

        public static bool SameNode(ITypeNode? a, ITypeNode? b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            if (a.Type != b.Type) return false;
            if (a.IsSpecialized != b.IsSpecialized) return false;
            if (BaseName(a) != BaseName(b)) return false;
            if (!a.IsSpecialized) return true;
            if (a.GenericArguments.Count != b.GenericArguments.Count) return false;
            for (var i = 0; i < a.GenericArguments.Count; i++)
            {
                if (!SameArg(a.GenericArguments[i], b.GenericArguments[i]))
                    return false;
            }
            return true;
        }

        // One generic argument: nested generics compare as nodes (structure);
        // non-generic args compare by their flavor-stripped FullName (covers
        // basic types, whose TypeNodes are shared singletons anyway).
        private static bool SameArg(IType a, IType b)
        {
            if (a.GenericArguments.Count > 0 || b.GenericArguments.Count > 0)
                return SameType(a, b);
            return WithoutFlavor(a) == WithoutFlavor(b);
        }

        /// <summary>
        /// The mutability rule for TYPE ARGUMENTS (the argument-level half of assignability):
        /// may `a` be used as a view of `b`? Arguments are compared only between two types of
        /// the SAME structure — two instantiations of one generic definition (`List&lt;RFoo&gt;`
        /// and `List&lt;mut RFoo&gt;`) line up argument by argument. A conversion between
        /// different structures (a class to an interface it implements, a primitive widening)
        /// has no corresponding argument positions: not applicable here, returns true as before.
        /// <list type="bullet">
        /// <item>an argument going from mutable to immutable (dropping mutability): allowed;</item>
        /// <item>an argument going from immutable to mutable: allowed for a value type (the
        ///         element is a copy, it cannot reach the original object), rejected for a
        ///         reference type;</item>
        /// <item>arguments nested inside an argument get the same question, recursively.</item>
        /// </list>
        /// The same node object (the common "same type" assignment) short-circuits, so the
        /// VM's hot path does no extra comparison.
        /// </summary>
        public static bool TypeArgsMutabilityCompatible(IType a, IType b)
        {
            if (ReferenceEquals(a.TypeNode, b.TypeNode)) return true;
            if (!SameNode(a.TypeNode, b.TypeNode)) return true;
            return ArgsCompatible(a.GenericArguments, b.GenericArguments);
        }

        private static bool ArgsCompatible(List<IType> from, List<IType> to)
        {
            if (from.Count != to.Count) return true;
            for (var i = 0; i < from.Count; i++)
            {
                if (!ArgViewAllowed(from[i], to[i]))
                    return false;
            }
            return true;
        }

        // One argument pair: the mutability DIRECTION at this position, then
        // the same question for the arguments nested inside it.
        private static bool ArgViewAllowed(IType from, IType to)
        {
            var directionOk = to.IsMutable != Mutability.Mutable      // target not mutable: no widening
                || from.IsMutable == Mutability.Mutable;              // mutable -> mutable
            if (!directionOk && !IsValueTypeArg(from))                // immutable -> mutable: reference type rejected
                return false;
            return TypeArgsMutabilityCompatible(from, to);
        }

        /// <summary>
        /// A "value type" in argument position, decided all the way down: adding a `mut`
        /// view to a value of the type can never reach a SHARED reference object. A shallow
        /// test is not enough — an enum whose payload is a reference class, or a value class
        /// with such an enum in a field, is copied on assignment but the reference inside it
        /// is shared, so a widened view could still write through it.
        /// <list type="bullet">
        /// <item>primitives (incl. string and char; function types excluded): yes;</item>
        /// <item>an enum: yes when EVERY payload type is a value type (recursively) —
        ///         payload-less variants are void and never an obstacle;</item>
        /// <item>a class: yes when it is classified as a value class (explicit or by the
        ///         pass-05 auto-classification, incl. its IValueType vtable) AND every field
        ///         type is a value type (recursively);</item>
        /// <item>interfaces, arrays, anything else: no.</item>
        /// </list>
        /// A dependency cycle (a type containing itself) counts as "not a value type"; the
        /// visiting set holds the path being walked, so it is re-usable after each branch.
        /// </summary>
        private static bool IsValueTypeArg(IType t)
            => MutViewReachesNoSharedReference(t, []);

        /// <summary>
        /// The same deep value-type question, exposed for the call-boundary
        /// argument mutability check (F2d): an immutable argument can be
        /// passed to a `mut` reference parameter only when widening the view
        /// can never reach a shared reference object.
        /// </summary>
        public static bool IsDeepValueType(IType t)
            => MutViewReachesNoSharedReference(t, []);

        private static bool MutViewReachesNoSharedReference(IType t, HashSet<ITypeNode> visiting)
        {
            var node = t.TypeNode;
            if (node == null) return false;

            if (node is BasicTypeNode)
                return !t.IsFunctionType;

            if (node is IEnumNode enumNode)
            {
                // A generic template (`Option<?>`) has no payload types to look at.
                if (enumNode.IsGeneric && !enumNode.IsSpecialized) return false;
                if (!visiting.Add(node)) return false; // cycle
                try
                {
                    // Same walk the auto-classification uses (IsTypeValueLike): every
                    // declared variant payload. A payload-less variant is void here.
                    foreach (var decl in enumNode.EnumDeclarations)
                    {
                        var payload = decl.TypeInfo;
                        if (payload == null || payload.TypeNode == null) continue;
                        if (payload.IsVoidType) continue;
                        if (!MutViewReachesNoSharedReference(payload, visiting))
                            return false;
                    }
                    return true;
                }
                finally { visiting.Remove(node); }
            }

            if (node is IClassNode classNode)
            {
                // Classified as a value class only — a class that merely offers ICopy
                // is laid out as a reference and is not safe to widen.
                if (!IRTypeClassifier.IsValueClassIncludingAuto(classNode)) return false;
                if (!visiting.Add(node)) return false; // cycle
                try
                {
                    foreach (var symbol in classNode.Symbols)
                    {
                        if (!symbol.IsClassMember || !symbol.IsVariable) continue;
                        var fieldType = symbol.TypeInfo;
                        if (fieldType == null || fieldType.TypeNode == null) continue;
                        if (!MutViewReachesNoSharedReference(fieldType, visiting))
                            return false;
                    }
                    return true;
                }
                finally { visiting.Remove(node); }
            }

            // Interfaces, arrays and everything else are reference types.
            return false;
        }
    }
}

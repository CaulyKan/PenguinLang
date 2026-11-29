namespace BabyPenguin.Type
{
    /// <summary>
    /// Dense native array type node `array<T>`. Reference type (GC object,
    /// fixed length after creation). One node per (element type node,
    /// element mutability) pair, cached on the SemanticModel
    /// (GetArrayTypeNode). Not generic in the template sense: the element is
    /// always a concrete type node at resolution time, so generic
    /// substitution (T -> i32) happens naturally when the element name is
    /// resolved inside a specialized scope.
    /// <para>
    /// ELEMENT mutability is part of the node identity (F3-A):
    /// <c>array&lt;mut T&gt;</c> (a mutable element read view) and
    /// <c>array&lt;T&gt;</c> (the default immutable element view) are two
    /// different types. <c>array&lt;!mut T&gt;</c> is the explicit spelling
    /// of the immutable view and folds into the same node as the bare
    /// spelling (both print <c>array&lt;T&gt;</c>). The array's OWN
    /// mutability (<c>mut array&lt;...&gt;</c>, the container view that
    /// gates set/fill) lives on the IType wrapper, not here.
    /// </para>
    /// </summary>
    public class ArrayTypeNode : ITypeNode
    {
        public ArrayTypeNode(SemanticModel model, ITypeNode elementNode, Mutability elementMutability = Mutability.Auto)
        {
            Model = model;
            ElementNode = elementNode;
            // `!mut T` and the unmarked `T` are the same immutable element
            // view; only an explicit `mut` creates a distinct type, so both
            // immutable spellings share one node (and one display spelling).
            ElementMutability = elementMutability == Mutability.Mutable ? Mutability.Mutable : Mutability.Auto;
        }

        public SemanticModel Model { get; }

        public ITypeNode ElementNode { get; }

        /// <summary>Element view mutability: Mutable for `array&lt;mut T&gt;`,
        /// Auto (the immutable default) for `array&lt;T&gt;` / `array&lt;!mut T&gt;`.</summary>
        public Mutability ElementMutability { get; }

        /// <summary>The element's type text in the angle brackets (with the
        /// `mut ` prefix when the element view is mutable).</summary>
        public string ElementText => (ElementMutability == Mutability.Mutable ? "mut " : "") + ElementNode.FullName();

        /// <summary>The element's READ view: Mutable for `array&lt;mut T&gt;`,
        /// otherwise the immutable default (matching ResolveType conventions).</summary>
        public IType ElementType => ElementNode.ToType(
            ElementMutability == Mutability.Mutable ? Mutability.Mutable : Mutability.Immutable);

        public string Name => "array<" + (ElementMutability == Mutability.Mutable ? "mut " : "") + ElementNode.Name + ">";

        private string? _fullName;
        public string FullName() => _fullName ??= "array<" + ElementText + ">";

        public INamespace? Namespace => null;

        public TypeEnum Type => TypeEnum.Array;

        public List<string> GenericDefinitions => [];

        public ITypeNode? GenericType { get; set; }

        private List<IType>? _genericArguments;

        /// <summary>Element type as the single generic argument (for for-in
        /// desugaring and the F2c type-argument mutability rule). A mutable
        /// element view carries the Mutable flavor, so `array&lt;T&gt;` and
        /// `array&lt;mut T&gt;` are told apart by the argument comparison.</summary>
        public List<IType> GenericArguments
        {
            get => _genericArguments ??= [ElementNode.ToType(ElementMutability)];
            set => _genericArguments = value;
        }

        public List<ITypeNode> GenericInstances => [];

        public SourceLocation SourceLocation => SourceLocation.Empty();

        public SyntaxNode? SyntaxNode => null;

        public int PassIndex { get; set; } = int.MaxValue;

        public ITypeNode Specialize(List<IType> genericArguments)
            => throw new BabyPenguinException("Cannot specialize an array type.", null, code: ErrorCode.E_GENERIC_ARITY);

        override public string ToString() => FullName();

        private IType? _immutable;
        private IType? _mutable;

        public IType ToType(Mutability isMutable)
        {
            // Bare `array<T>` (Auto, no mutability prefix) defaults IMMUTABLE,
            // the same immutable-by-default rule as every other type. Reads
            // (at/size/iter) take immutable receivers; writes (set/iter_mut/
            // fill) require an explicit `mut array<T>`.
            if (isMutable == Mutability.Mutable)
                return _mutable ??= new ArrayType(Model, this, Mutability.Mutable);
            return _immutable ??= new ArrayType(Model, this, Mutability.Immutable);
        }
    }

    /// <summary>
    /// The IType wrapper for `array<T>`. Identity is per (element node,
    /// element mutability, container mutability): two array types are
    /// cast-compatible only when their element nodes are the same object (no
    /// covariance); element-mutability differences are then judged by the
    /// F2c type-argument rule (immutable -> mutable rejected for reference
    /// elements, allowed for deep value-type elements).
    /// </summary>
    public class ArrayType(SemanticModel model, ArrayTypeNode node, Mutability isMutable) : IType
    {
        public SemanticModel Model { get; } = model;

        public ArrayTypeNode ArrayTypeNode { get; } = node;

        public ITypeNode TypeNode => ArrayTypeNode;

        public string Name => ArrayTypeNode.Name;

        private string? _fullName;
        public string FullName()
        {
            if (_fullName != null)
                return _fullName;
            var n = ArrayTypeNode.FullName();
            if (IsMutable == Mutability.Mutable)
                n = "mut " + n;
            else if (IsMutable == Mutability.Immutable)
                n = "!mut " + n;
            _fullName = n;
            return n;
        }

        public List<IType> GenericArguments => ArrayTypeNode.GenericArguments;

        /// <summary>The element's READ view: Mutable for `array&lt;mut T&gt;`
        /// (reference elements are mutable views; value-type elements are
        /// still copies), Immutable otherwise.</summary>
        public IType ElementType => ArrayTypeNode.ElementType;

        public INamespace? Namespace => null;

        public TypeEnum Type => TypeEnum.Array;

        public Mutability IsMutable { get; } = isMutable;

        public bool CanImplicitlyCastToWithoutMutability(IType other)
            // Structure is judged with element mutability FLAVOR-BLIND (like
            // every generic argument): `array<T>` vs `array<mut T>` pass here
            // and IType.CanImplicitlyCastTo then asks
            // TypeStructure.TypeArgsMutabilityCompatible, which rejects
            // gaining a mutable view over a reference element and allows it
            // for a deep value-type element (the F2c rule).
            => other.Type == TypeEnum.Array
               && other.TypeNode is ArrayTypeNode otherNode
               && TypeStructure.SameNode(ArrayTypeNode.ElementNode, otherNode.ElementNode);

        public IType WithMutability(Mutability isMutable)
        {
            if (isMutable == Mutability.Auto)
                isMutable = Mutability.Immutable;
            return IsMutable == isMutable ? this : ArrayTypeNode.ToType(isMutable) as IType ?? this;
        }

        public override string ToString() => (this as IType).FullName();
    }
}

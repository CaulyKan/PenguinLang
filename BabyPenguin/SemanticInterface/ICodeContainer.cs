using System.Globalization;
using System.Reflection;
using BabyPenguin.SemanticNode;
using BabyPenguin.VirtualMachine;

namespace BabyPenguin.SemanticInterface
{
    public interface ICodeContainer : ISymbolContainer, ISemanticNode
    {
        List<BabyPenguinIR> Instructions { get; }

        SyntaxNode? CodeSyntaxNode { get; }

        IType ReturnTypeInfo { get; set; }

        void CompileSyntaxStatements()
        {
            if (CodeSyntaxNode is Statement statement)
            {
                AddStatement(statement);
            }
            else if (CodeSyntaxNode is CodeBlockExpression codeBlockExpression)
            {
                // Execute all block items as statements
                foreach (var item in codeBlockExpression.BlockItems)
                {
                    AddCodeBlockItem(item);
                }
                // Evaluate trailing expression and generate implicit return
                if (codeBlockExpression.TrailingExpression != null)
                {
                    var resultSymbol = AddExpression(codeBlockExpression.TrailingExpression, false);
                    // An implicit return stores into the declared return type's slot
                    // (F7) exactly like a `return` statement.
                    CheckReturnMutability(resultSymbol, codeBlockExpression.TrailingExpression,
                        codeBlockExpression.TrailingExpression.SourceLocation);
                    if (resultSymbol.TypeInfo != ReturnTypeInfo)
                    {
                        if (resultSymbol.TypeInfo.IsVoidType && (this as IFunction)?.IsGenerator == true)
                        {
                            AddInstruction(new ReturnInstruction(codeBlockExpression.TrailingExpression.SourceLocation, resultSymbol, ReturnStatus.Finished));
                        }
                        else
                        {
                            var temp = AllocTempSymbol(ReturnTypeInfo, codeBlockExpression.TrailingExpression.SourceLocation);
                            AddAssignmentExpression(new(resultSymbol), temp, false, null, codeBlockExpression.TrailingExpression.SourceLocation);
                            resultSymbol = temp;
                            AddInstruction(new ReturnInstruction(codeBlockExpression.TrailingExpression.SourceLocation, resultSymbol, ReturnStatus.Finished));
                        }
                    }
                    else
                    {
                        AddInstruction(new ReturnInstruction(codeBlockExpression.TrailingExpression.SourceLocation, resultSymbol, ReturnStatus.Finished));
                    }
                }
            }
        }

        public string PrintInstructionsTable()
        {
            var table = new ConsoleTable("Instruction", "OP1", "OP2", "Result", "Labels", "Location");
            foreach (var ins in Instructions)
            {
                table.AddRow(ins.StringCommand, ins.StringOP1, ins.StringOP2, ins.StringResult, ins.StringLabels, ins.SourceLocation);
            }
            return table.ToMarkDownString();
        }

        public void AddCodeBlockItem(CodeBlockItem item)
        {
            switch (item.Type)
            {
                case CodeBlockItem.CodeBlockItemType.Statement:
                    AddStatement(item.Statement!);
                    break;
                case CodeBlockItem.CodeBlockItemType.Declaration:
                    AddLocalDeclaration(item.Declaration!);
                    break;
                case CodeBlockItem.CodeBlockItemType.TypeReference:
                    // no need to emit instructions, do nothing
                    break;
                default:
                    throw new NotImplementedException();
            }
        }

        public IType InferVariableType(ISymbol symbol)
        {
            if (symbol.WithoutMutability() is VariableSymbol variableSymbol)
            {
                // 只处理有初始化表达式的变量
                if (variableSymbol.Declaration?.InitializeExpression == null)
                {
                    // 对于没有初始化表达式的变量，如果需要类型推断，这是一个错误
                    if (variableSymbol.TypeInferStatus != TypeInferStatus.ExplicitTyped)
                    {
                        throw new BabyPenguinException($"Variable '{variableSymbol.Name}' requires type inference but has no initializer", variableSymbol.SourceLocation, code: ErrorCode.E_TYPE_INFERENCE);
                    }
                    else return variableSymbol.TypeInfo;
                }

                // 尝试直接解析NewExpression类型
                if (variableSymbol.Declaration.InitializeExpression is NewExpression newExpr && newExpr.TypeSpecifier != null)
                {
                    var typeName = newExpr.TypeSpecifier.Name;
                    var type = Model.ResolveType(typeName, scope: this);
                    if (type != null)
                    {
                        // `let v = new Foo()` infers an IMMUTABLE value: the
                        // binding is immutable AND the value cannot be mutated
                        // through it (no `mut this` method calls, no `mut`
                        // field writes) — the mutable form is `let mut v = ...`,
                        // which infers a mutable value AND a reassignable binding.
                        if (variableSymbol.TypeInferStatus == TypeInferStatus.NeedTypeInferToMutable)
                        {
                            variableSymbol.TypeInfo = type.WithMutability(Mutability.Mutable);
                            variableSymbol.IsMutable = Mutability.Mutable;
                        }
                        else
                        {
                            variableSymbol.TypeInfo = type.WithMutability(Mutability.Immutable);
                        }
                        variableSymbol.TypeInferStatus = TypeInferStatus.ExplicitTyped;
                        return variableSymbol.TypeInfo;
                    }
                }

                // 尝试使用代码容器解析表达式类型
                ICodeContainer? codeContainer = this;

                if (codeContainer != null)
                {
                    var type = codeContainer.ResolveExpressionType(variableSymbol.Declaration.InitializeExpression);
                    if (variableSymbol.TypeInferStatus == TypeInferStatus.NeedTypeInferToMutable)
                    {
                        variableSymbol.TypeInfo = type.WithMutability(Mutability.Mutable);
                        // `let mut x = <expr>` makes the binding reassignable; without
                        // this, IsMutable stays Auto and ResolveShortSymbol wraps the
                        // symbol in an immutable MutableSymbolProxy, so any later
                        // assignment fails E_MUTABILITY.
                        variableSymbol.IsMutable = Mutability.Mutable;
                    }
                    else
                    {
                        // `let x = <expr>` infers an immutable value regardless of
                        // the expression's own mutability (a `new` expression is
                        // mutable; a function returning `mut T` stays mutable at
                        // its source — neither leaks into the binding).
                        variableSymbol.TypeInfo = type.WithMutability(Mutability.Immutable);
                    }
                    variableSymbol.TypeInferStatus = TypeInferStatus.ExplicitTyped;
                    return variableSymbol.TypeInfo;
                }
                else
                {
                    throw new BabyPenguinException($"Cannot find suitable code container for type inference of variable '{variableSymbol.Name}' in container '{GetType()}'", variableSymbol.SourceLocation, code: ErrorCode.E_TYPE_INFERENCE);
                }
            }
            else throw new NotImplementedException();
        }

        /// <summary>
        /// Symbols invisible to name resolution right now (see
        /// CodeContainerStorage.InitializingVariables) — null when the window is
        /// empty so the resolution fast path pays nothing.
        /// </summary>
        private IReadOnlyCollection<ISymbol>? InitializingExcludes =>
            CodeContainerData.InitializingVariables.Count == 0 ? null : [.. CodeContainerData.InitializingVariables];

        public ISymbol AddLocalDeclaration(Declaration item, bool generateCode = true)
        {
            var symbol = Model.ResolveShortSymbol(item.Name, scope: this, requireSymbolTypeInferred: false, expressionScopeId: item.ScopeId, referenceLocation: item.SourceLocation) ??
                throw new BabyPenguinException($"Cant resolve symbol '{item.Name}'", item.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);

            // Open the declaration's initializer resolution window: the declared
            // name resolves to outer symbols (a same-named function) inside its
            // own initializer, never to the variable being declared.
            CodeContainerData.InitializingVariables.Push(symbol.WithoutMutability());
            try
            {
                if (symbol.TypeInferStatus != TypeInferStatus.ExplicitTyped)
                    InferVariableType(symbol);
            }
            finally
            {
                CodeContainerData.InitializingVariables.Pop();
            }

            // Static topology bookkeeping: a module (ported class) instantiated
            // in a construct body joins the pool checked for unconnected
            // inputs. Only direct `let x = new C()` initializers are tracked —
            // aliases and nested instantiations are beyond the static view.
            if (item.InitializeExpression is NewExpression
                && this is IFunction declFunc
                && (declFunc.Name.StartsWith(BabyPenguin.SemanticPass.SemanticScopingPass.ConstructPrefix)
                    || declFunc.Name.StartsWith(BabyPenguin.SemanticPass.SemanticScopingPass.ClassConstructPrefix)))
            {
                var declSymbol = symbol.WithoutMutability();
                var declClass = declSymbol.TypeInfo.WithMutability(Mutability.Auto).FullName();
                if (PortRegistry.ClassHasPorts(declClass))
                    CodeContainerData.NewedModules.Add((declSymbol, declClass, item.SourceLocation));
            }

            if (item.InitializeExpression != null && generateCode)
            {
                CodeContainerData.InitializingVariables.Push(symbol.WithoutMutability());
                try
                {
                    AddExpression(item.InitializeExpression, true, symbol);
                }
                finally
                {
                    CodeContainerData.InitializingVariables.Pop();
                }
            }

            return symbol;
        }

        /// <summary>
        /// Finds the VariableSymbol that pass 03 elaborated for a `for` loop's own
        /// declaration, by declaration identity (never by name — several loops in
        /// one block may reuse a name). Walks the enclosing scope chain because the
        /// body may be compiled by a nested container (lambda/construct). Returns
        /// null when no symbol carries this declaration (caller falls back to name
        /// resolution).
        /// </summary>
        private ISymbol? FindForLoopVariableSymbol(Declaration declaration)
        {
            ISemanticScope? scope = this;
            while (scope != null)
            {
                if (scope is ISymbolContainer container)
                {
                    foreach (var candidate in container.Symbols)
                    {
                        if (candidate.WithoutMutability() is VariableSymbol variable
                            && ReferenceEquals(variable.Declaration, declaration))
                        {
                            return candidate;
                        }
                    }
                }
                scope = scope.Parent;
            }
            return null;
        }

        public string CreateLabel() => $"{Name}_{counter++}";

        public class CodeContainerStorage
        {
            public Stack<CurrentWhileLoopInfo> CurrentWhileLoop { get; } = new Stack<CurrentWhileLoopInfo>();

            /// <summary>
            /// Name-resolution exclusion window: the local variables whose `let`
            /// initializers are CURRENTLY being compiled (innermost last). While a
            /// declaration's initializer is resolved/generated, the declared name
            /// must NOT resolve to the variable itself — it is not in scope until
            /// the declaration completes (EmperorPenguin's binding order). A same-
            /// named outer function therefore wins inside the initializer
            /// (`let f: string = f("x")` calls the function, matching EP Pass2/3).
            /// Entries are un-proxied core symbols (see WithoutMutability()).
            /// </summary>
            public Stack<ISymbol> InitializingVariables { get; } = new Stack<ISymbol>();

            /// <summary>
            /// try/catch protected ranges of this container, in semantic-instruction
            /// indices. Registered innermost-first (nested tries compile their inner
            /// region before the enclosing one registers). Translated into
            /// IRFunction.CatchRegions by the IR generator.
            /// </summary>
            public List<SemanticCatchRegion> CatchRegions { get; } = [];

            /// <summary>
            /// Implicit wire-net hubs already materialized in this construct
            /// (new + seed emitted once per hub per construct body).
            /// </summary>
            public HashSet<ISymbol> InitializedNets { get; } = [];

            /// <summary>
            /// Static port-topology bookkeeping for construct bodies:
            /// every input-port connect sink, as (owner symbol full name +
            /// port, location). Pooling all construct functions of one scope
            /// gives the multi-driver and unconnected-input audits their
            /// view.
            /// </summary>
            public List<(string SinkKey, SourceLocation Location)> ConnectedInputSinks { get; } = [];

            /// <summary>
            /// Modules instantiated by a `let x = new C()` in this construct
            /// (C declares ports): (symbol, class full name, location). Each
            /// instantiation's inputs must be connected in the same pool or
            /// carry defaults.
            /// </summary>
            public List<(ISymbol Symbol, string ClassFullName, SourceLocation Location)> NewedModules { get; } = [];
        }

        /// <summary>
        /// A try/catch protected range at the semantic-instruction level:
        /// instructions [StartIndex, HandlerIndex) form the try body (plus the
        /// branch that skips the handler); HandlerIndex is the first instruction
        /// of the catch body. CatchSymbol is the catch variable the runtime error
        /// object is bound to when the handler is entered.
        /// </summary>
        public sealed record SemanticCatchRegion(int StartIndex, int HandlerIndex, ISymbol CatchSymbol);

        public record CurrentWhileLoopInfo(string BeginLabel, string EndLabel)
        {
            public ISymbol? BreakValueSymbol { get; set; }
        }

        public CodeContainerStorage CodeContainerData { get; }

        public void AddStatement(Statement item)
        {
            switch (item.StatementType)
            {
                case Statement.Type.Empty:
                    break;
                case Statement.Type.AssignmentStatement:
                    {
                        var rightVar = AddExpression(item.AssignmentStatement!.RightHandSide!, false);
                        ISymbol? member = null;
                        ISymbol? target;
                        var lhsEffective = item.AssignmentStatement.LeftHandSide!.GetEffectiveExpression();
                        bool isMemberAccess = lhsEffective is MemberAccessExpression;

                        if (!isMemberAccess)
                        {
                            // Simple identifier assignment
                            if (lhsEffective is PrimaryExpression primaryExp && primaryExp.PrimaryExpressionType == PrimaryExpression.Type.Identifier)
                            {
                                target = Model.ResolveShortSymbol(primaryExp.Identifier!.Name,
                                    s => !s.IsClassMember,
                                    scope: this, expressionScopeId: item.ScopeId, referenceLocation: primaryExp.SourceLocation);
                            }
                            else
                            {
                                throw new BabyPenguinException($"Invalid assignment target '{item.AssignmentStatement.LeftHandSide!.BuildText()}'", item.AssignmentStatement.LeftHandSide.SourceLocation, code: ErrorCode.E_INTERNAL);
                            }
                        }
                        else
                        {
                            // Member access assignment: a.b = value, a.b.c = value, etc.
                            // Collect member chain from innermost to outermost
                            var memberChain = new List<Identifier>();
                            ISyntaxExpression currentExpr = lhsEffective;
                            while (currentExpr is MemberAccessExpression innerMa)
                            {
                                memberChain.Add(innerMa.Member!);
                                currentExpr = innerMa.BaseExpression!;
                            }
                            memberChain.Reverse();

                            // Resolve base expression
                            var baseEffective = currentExpr.GetEffectiveExpression();
                            if (baseEffective is PrimaryExpression basePrimary && basePrimary.PrimaryExpressionType == PrimaryExpression.Type.Identifier)
                            {
                                target = Model.ResolveShortSymbol(basePrimary.Identifier!.Name,
                                    s => !s.IsClassMember, scope: this, expressionScopeId: item.ScopeId, referenceLocation: basePrimary.SourceLocation);
                                if (target == null)
                                    throw new BabyPenguinException($"Cant resolve symbol '{basePrimary.Identifier.Name}'", basePrimary.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            }
                            else
                            {
                                // Writing through a non-lvalue base (call /
                                // cast / new / postfix result) would silently
                                // mutate a discarded copy under value-copy
                                // semantics — reject at compile time.
                                if (baseEffective is FunctionCallExpression
                                    or CastExpression
                                    or NewExpression
                                    or PostfixExpression)
                                {
                                    throw new BabyPenguinException(
                                        $"Cannot assign to member of non-lvalue expression '{baseEffective.BuildText()}' (result of a call/cast is a temporary copy)",
                                        baseEffective.SourceLocation, code: ErrorCode.E_MUTABILITY);
                                }
                                target = AddExpression(currentExpr, false);
                            }

                            // Iterate through the chain, checking mutability and generating IR for intermediates
                            for (int i = 0; i < memberChain.Count; i++)
                            {
                                var memberId = memberChain[i];
                                var symbolName = target.TypeInfo.FullName() + "." + memberId.Name;
                                member = Model.ResolveSymbol(symbolName, scope: this);
                                if (member == null)
                                    throw new BabyPenguinException($"Cant resolve symbol '{memberId.Name}'", memberId.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);

                                // check mutability
                                if (member.IsMutable == Mutability.Mutable)
                                    member = new MutableSymbolProxy(member, Mutability.Mutable);
                                else if (member.IsMutable == Mutability.Immutable)
                                    member = new MutableSymbolProxy(member, Mutability.Immutable);
                                else if (member.IsMutable == Mutability.Auto)
                                {
                                    if (target.IsMutable == Mutability.Mutable && member.IsMutable != Mutability.Mutable)
                                        member = new MutableSymbolProxy(member, Mutability.Mutable);
                                    else if (target.IsMutable == Mutability.Immutable && member.IsMutable != Mutability.Immutable)
                                        member = new MutableSymbolProxy(member, Mutability.Immutable);
                                }

                                if (i < memberChain.Count - 1)
                                {
                                    // Intermediate level - generate read and update target
                                    var effectiveType = member.IsMutable != Mutability.Auto
                                        ? member.TypeInfo.WithMutability(member.IsMutable)
                                        : member.TypeInfo;
                                    var temp = AllocTempSymbol(effectiveType, memberId.SourceLocation);
                                    if (target.TypeInfo.IsEnumType && !member.IsFunction)
                                        AddInstruction(new ReadEnumInstruction(memberId.SourceLocation, target, temp));
                                    else
                                        AddInstruction(new ReadMemberInstruction(memberId.SourceLocation, member, target, temp, false));
                                    target = temp;
                                }
                            }
                        }

                        if (target == null)
                        {
                            throw new BabyPenguinException($"Cant resolve symbol '{item.AssignmentStatement.LeftHandSide}'", item.AssignmentStatement.LeftHandSide.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                        }
                        else
                        {
                            if (item.AssignmentStatement.AssignmentOperator == AssignmentOperatorEnum.Assign)
                            {
                                if (!isMemberAccess)
                                {
                                    AddAssignmentExpression(new(rightVar), target, false, null, item.SourceLocation,
                                        item.AssignmentStatement!.RightHandSide!);
                                    EmitNetWriteHook(target, null, rightVar, item.SourceLocation);
                                }
                                else
                                {
                                    // RTL port permission matrix + output-write sugar.
                                    if (isMemberAccess && member != null && PortRegistry.Find(target.TypeInfo.WithMutability(Mutability.Auto).FullName(), member.Name) is PortMeta portMeta)
                                    {
                                        if (portMeta.IsInput)
                                            throw new BabyPenguinException($"Cannot write to input port '{member.Name}' — inputs are wired exclusively through connect", item.SourceLocation, code: ErrorCode.E_MUTABILITY);
                                        if (target.Name != "this")
                                            throw new BabyPenguinException($"Cannot drive output port '{member.Name}' of another module from outside '{target.TypeInfo.WithMutability(Mutability.Auto).FullName()}'", item.SourceLocation, code: ErrorCode.E_MUTABILITY);

                                        DriverRegistry.AddBodyDriver(target.TypeInfo.WithMutability(Mutability.Auto).FullName(), member.Name, Name, item.SourceLocation);

                                        // `this.y = v` desugars to `this.y.write(v)` — the
                                        // assignment is a potential suspension point (fan-out
                                        // hub writes every subscribed wire).
                                        var payloadAuto = portMeta.PayloadType.WithMutability(Mutability.Auto);
                                        // write is declared on ISink (IChannel inherits it)
                                        var writeSym = Model.ResolveSymbol($"__builtin.ISink<{payloadAuto.FullName()}>.write")
                                            ?? throw new BabyPenguinException($"Cant resolve __builtin.ISink<{payloadAuto.FullName()}>.write", item.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                                        var channelTemp = AllocTempSymbol(member.TypeInfo, item.SourceLocation);
                                        AddInstruction(new ReadMemberInstruction(item.SourceLocation, member, target, channelTemp, false));
                                        var methodRef = AllocTempSymbol(writeSym.TypeInfo, item.SourceLocation);
                                        AddInstruction(new ReadMemberInstruction(item.SourceLocation, writeSym, channelTemp, methodRef, true));
                                        AddInstruction(new FunctionCallInstruction(item.SourceLocation, methodRef, [rightVar], null));
                                        break;
                                    }

                                    var isInitial = this.Name == "new" && target.Name == "this";
                                    AddAssignmentExpression(new(rightVar), member!, isInitial, target, item.SourceLocation,
                                        item.AssignmentStatement!.RightHandSide!);
                                    EmitNetWriteHook(target, member!, rightVar, item.SourceLocation);
                                }
                            }
                            else
                            {
                                var op = item.AssignmentStatement.AssignmentOperator switch
                                {
                                    AssignmentOperatorEnum.AddAssign => BinaryOperatorEnum.Add,
                                    AssignmentOperatorEnum.SubtractAssign => BinaryOperatorEnum.Subtract,
                                    AssignmentOperatorEnum.MultiplyAssign => BinaryOperatorEnum.Multiply,
                                    AssignmentOperatorEnum.DivideAssign => BinaryOperatorEnum.Divide,
                                    AssignmentOperatorEnum.ModuloAssign => BinaryOperatorEnum.Modulo,
                                    AssignmentOperatorEnum.BitwiseAndAssign => BinaryOperatorEnum.BitwiseAnd,
                                    AssignmentOperatorEnum.BitwiseOrAssign => BinaryOperatorEnum.BitwiseOr,
                                    AssignmentOperatorEnum.BitwiseXorAssign => BinaryOperatorEnum.BitwiseXor,
                                    _ => throw new NotImplementedException(),
                                };
                                if (!isMemberAccess)
                                {
                                    var temp = AllocTempSymbol(target.TypeInfo, item.SourceLocation);
                                    var rhsOperand = CompoundAssignOperand(item.AssignmentStatement!.RightHandSide!,
                                        rightVar, target.TypeInfo, item.SourceLocation);
                                    AddInstruction(new BinaryOperationInstruction(item.SourceLocation, op, target, rhsOperand, temp));
                                    AddAssignmentExpression(new(temp), target, false, null, item.SourceLocation);
                                    EmitNetWriteHook(target, null, temp, item.SourceLocation);
                                }
                                else
                                {
                                    // Compound assignment on a port would write the
                                    // channel field itself — the permission matrix
                                    // (inputs connect-only, outputs write-only-by-
                                    // owner) has no read-modify-write form.
                                    if (member != null && PortRegistry.Find(target.TypeInfo.WithMutability(Mutability.Auto).FullName(), member.Name) != null)
                                        throw new BabyPenguinException($"Compound assignment is not supported on port '{member.Name}' — use write()/assignment on the output, connect on the input", item.SourceLocation, code: ErrorCode.E_MUTABILITY);
                                    var tempBeforeCalc = AddExpression((MemberAccessExpression)lhsEffective, false);
                                    var rhsOperand = CompoundAssignOperand(item.AssignmentStatement!.RightHandSide!,
                                        rightVar, tempBeforeCalc.TypeInfo, item.SourceLocation);
                                    var tempAfterCalc = AllocTempSymbol(ResolveBinaryOperationType(op, [tempBeforeCalc.TypeInfo, rhsOperand.TypeInfo], item.SourceLocation), item.SourceLocation);
                                    AddInstruction(new BinaryOperationInstruction(item.SourceLocation, op, tempBeforeCalc, rhsOperand, tempAfterCalc));
                                    // A compound assignment is still an assignment: it
                                    // goes through the same mutability check as a plain
                                    // one (`h.leaf.v += 1` writes an Auto field read
                                    // through an immutable base and must be rejected).
                                    // `to` is the last member of the chain — its
                                    // IsMutable was computed against the base view above.
                                    var isInitial = this.Name == "new" && target.Name == "this";
                                    tempAfterCalc = CheckAssignmentMutability(member!, tempAfterCalc, isInitial, item.SourceLocation);
                                    if (target.TypeInfo.IsEnumType)
                                        AddInstruction(new WriteEnumInstruction(item.SourceLocation, tempAfterCalc, target));
                                    else
                                        AddInstruction(new WriteMemberInstruction(item.SourceLocation, member!, tempAfterCalc, target));
                                    EmitNetWriteHook(target, member!, tempAfterCalc, item.SourceLocation);
                                }
                                break;
                            }
                        }
                        break;
                    }
                case Statement.Type.ExpressionStatement:
                    {
                        AddExpression(item.ExpressionStatement!.Expression!, false);
                        break;
                    }
                case Statement.Type.SubBlock:
                    {
                        foreach (var subItem in item.CodeBlockExpression!.BlockItems)
                        {
                            AddCodeBlockItem(subItem);
                        }
                        break;
                    }
                case Statement.Type.IfStatement:
                    {
                        var ifStatement = item.IfStatement!;
                        if (ifStatement.Condition is TryBindExpression tryBindCond)
                        {
                            CompileTryBindIf(ifStatement, tryBindCond);
                            break;
                        }
                        var conditionVar = AddExpression(ifStatement.Condition!, false);
                        if (!conditionVar.TypeInfo.IsBoolType)
                            throw new BabyPenguinException($"If condition must be bool type, but got '{conditionVar.TypeInfo}'", ifStatement.SourceLocation, code: ErrorCode.E_COND_NOT_BOOL);
                        if (ifStatement.HasElse)
                        {
                            var elseLabel = CreateLabel();
                            var endifLabel = CreateLabel();
                            AddInstruction(new GotoInstruction(ifStatement.Condition!.SourceLocation, elseLabel, conditionVar, false));
                            AddStatement(ifStatement.MainStatement!);
                            AddInstruction(new GotoInstruction(ifStatement.Condition!.SourceLocation, endifLabel));
                            AddInstruction(new NopInstuction(ifStatement.ElseStatement!.SourceLocation).WithLabel(elseLabel));
                            AddStatement(ifStatement.ElseStatement!);
                            AddInstruction(new NopInstuction(ifStatement.SourceLocation.EndLocation).WithLabel(endifLabel));
                        }
                        else
                        {
                            var endifLabel = CreateLabel();
                            AddInstruction(new GotoInstruction(ifStatement.Condition!.SourceLocation, endifLabel, conditionVar, false));
                            AddStatement(ifStatement.MainStatement!);
                            AddInstruction(new NopInstuction(ifStatement.SourceLocation.EndLocation).WithLabel(endifLabel));
                        }
                        break;
                    }
                case Statement.Type.WhileStatement:
                    {
                        var whileStatement = item.WhileStatement!;
                        if (whileStatement.Condition is TryBindExpression tryBindCond2)
                        {
                            CompileTryBindWhile(whileStatement, tryBindCond2);
                            break;
                        }
                        var beginLabel = CreateLabel();
                        AddInstruction(new NopInstuction(whileStatement.Condition!.SourceLocation).WithLabel(beginLabel));
                        var conditionVar = AddExpression(whileStatement.Condition!, false);
                        if (!conditionVar.TypeInfo.IsBoolType)
                            throw new BabyPenguinException($"While condition must be bool type, but got '{conditionVar.TypeInfo}'", whileStatement.SourceLocation, code: ErrorCode.E_COND_NOT_BOOL);
                        var endLabel = CreateLabel();

                        CodeContainerData.CurrentWhileLoop.Push(new CurrentWhileLoopInfo(beginLabel, endLabel));

                        AddInstruction(new GotoInstruction(whileStatement.Condition!.SourceLocation, endLabel, conditionVar, false));
                        AddStatement(whileStatement.BodyStatement!);
                        AddInstruction(new GotoInstruction(whileStatement.Condition!.SourceLocation, beginLabel));

                        CodeContainerData.CurrentWhileLoop.Pop();

                        AddInstruction(new NopInstuction(whileStatement.SourceLocation.EndLocation).WithLabel(endLabel));
                        break;
                    }
                case Statement.Type.ForStatement:
                    {
                        var forStatement = item.ForStatement!;
                        var decl = forStatement.Declaration!;
                        // The loop variable enters scope only AFTER its iterator
                        // expression is evaluated: `for (let m in m)` iterates the
                        // OUTER `m` (EmperorPenguin binds it that way). The symbol
                        // itself was registered in pass 03 at the declaration's own
                        // (earlier) position, so hide it while compiling the `in`
                        // expression through the same exclusion window used for a
                        // `let` initializer. The expression is bound twice (once
                        // directly, once inside the synthesized `<expr>.iter()`
                        // call below), so every binding of it runs in the window.
                        var ownLoopVar = FindForLoopVariableSymbol(forStatement.Declaration!);
                        ISymbol CompileIterableExpression(ISyntaxExpression iterableExpression)
                        {
                            if (ownLoopVar == null) return AddExpression(iterableExpression, false);
                            CodeContainerData.InitializingVariables.Push(ownLoopVar.WithoutMutability());
                            try { return AddExpression(iterableExpression, false); }
                            finally { CodeContainerData.InitializingVariables.Pop(); }
                        }
                        var iterableSymbol = CompileIterableExpression(forStatement.Expression!);
                        var iterableSymbolType = iterableSymbol.TypeInfo;

                        // The `in` expression must be either an IIterator<T> (used as-is) or an
                        // iterable implementing IIterable<T> (desugared to iter()). A for loop
                        // ALWAYS desugars to iter() — the read-only iterator path; a mutable
                        // iterator must be requested explicitly by the user
                        // (`for (let x : mut T in c.iter_mut())`). The loop variable's
                        // mutability no longer selects the iteration method (F3-B / R2); it
                        // only makes the binding reassignable and, over reference-type
                        // elements, requires a mutable element view (R3).
                        bool loopVarMutable = decl.SuggestMutableTypeInfer
                            || (decl.TypeSpecifier?.IsMutable ?? Mutability.Unspecified) == Mutability.Mutable;

                        ISymbol iteratorSymbol;
                        IType iteratorSymbolType;
                        IType elementType;

                        var iterableBaseName = iterableSymbolType.WithMutability(Mutability.Auto).FullName();
                        if (iterableBaseName.StartsWith("__builtin.IIterator<") &&
                            iterableSymbolType.GenericArguments.FirstOrDefault() is IType existingElem)
                        {
                            // Already an iterator — use it directly.
                            iteratorSymbol = iterableSymbol;
                            iteratorSymbolType = iterableSymbolType;
                            elementType = existingElem;
                        }
                        else if (iterableSymbolType.GenericArguments.FirstOrDefault() is IType castElem &&
                            Model.ResolveType($"__builtin.IIterator<{castElem.WithMutability(Mutability.Auto).FullName()}>") is IType castIface &&
                            iterableSymbolType.CanImplicitlyCastTo(castIface))
                        {
                            // Implicitly convertible to an iterator (e.g. IGenerator<T> which
                            // implements IIterator<T>) — cast to a mutable iterator and use it.
                            var mutIterType = castIface.WithMutability(Mutability.Mutable);
                            var temp = AllocTempSymbol(mutIterType, forStatement.SourceLocation, Mutability.Mutable);
                            AddCastExpression(new(iterableSymbol), temp, forStatement.SourceLocation);
                            iteratorSymbol = temp;
                            iteratorSymbolType = mutIterType;
                            elementType = castElem;
                        }
                        else
                        {
                            // Not an iterator: must be iterable. Synthesize `<expr>.iter()` and
                            // evaluate it through the normal member-call path so the concrete
                            // method (incl. interface dispatch) is resolved.
                            var methodName = "iter";
                            var memberAccess = new ReadMemberAccessExpression
                            {
                                BaseExpression = forStatement.Expression!,
                                Member = new SymbolIdentifier { LiteralName = methodName },
                                SourceLocation = forStatement.SourceLocation,
                            };
                            var iterCall = new FunctionCallExpression { Callee = memberAccess };
                            var iterSym = CompileIterableExpression(iterCall);
                            var iterType = iterSym.TypeInfo;
                            if (!iterType.WithMutability(Mutability.Auto).FullName().StartsWith("__builtin.IIterator<") ||
                                iterType.GenericArguments.FirstOrDefault() is not IType yieldedElem)
                                throw new BabyPenguinException($"For loop requires an iterable type (__builtin.IIterable<?>) or an iterator (__builtin.IIterator<?>), but got '{iterableSymbolType}'", forStatement.SourceLocation, code: ErrorCode.E_ITERATOR_INVALID);
                            iteratorSymbol = iterSym;
                            iteratorSymbolType = iterType;
                            elementType = yieldedElem;
                        }

                        // R3: a mutable loop variable needs either a MUTABLE element view
                        // (`List<mut T>`, an iterator yielding `mut T`) or a VALUE-type
                        // element (the loop variable is then a mutable COPY). Over an
                        // immutable REFERENCE-type element it is a compile error: the body
                        // would hold a writable view of an object the container exposes
                        // read-only, so writing through the loop variable would mutate the
                        // container's element. The explicit `!mut` view never counts.
                        if (loopVarMutable && elementType.IsMutable != Mutability.Mutable
                            && !IsValueTypeElement(elementType))
                            throw new BabyPenguinException(
                                $"Mutable loop variable '{decl.Name}' over an immutable reference-type element {elementType.FullName()}: a mutable loop variable requires a mutable element type (use a container of `mut T`) or an explicit `.iter_mut()`",
                                decl.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);

                        // Loop variable symbol.
                        ISymbol iterItemSymbol;
                        if (decl.TypeSpecifier == null)
                        {
                            // Untyped loop var: infer the type from the iterator's element type.
                            // Resolve the DECLARATION's own symbol by identity: a name lookup
                            // cannot tell two same-named loop variables apart (the second is
                            // stored under a `_N` Name and the first one wins the scope tie),
                            // so the first loop's symbol would stay uninferred
                            // (Tests/LetMutTest/TwoSameNamedUntypedLoopVars.md).
                            iterItemSymbol = FindForLoopVariableSymbol(forStatement.Declaration!)
                                ?? Model.ResolveShortSymbol(decl.Name, scope: this, requireSymbolTypeInferred: false, expressionScopeId: decl.ScopeId, referenceLocation: decl.SourceLocation)
                                ?? throw new BabyPenguinException($"Cant resolve symbol '{decl.Name}'", decl.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            if (iterItemSymbol.WithoutMutability() is VariableSymbol loopVar)
                            {
                                loopVar.TypeInfo = elementType;
                                loopVar.TypeInferStatus = TypeInferStatus.ExplicitTyped;
                                // `let mut x` in a for-loop: mutable binding (reassignable).
                                if (decl.SuggestMutableTypeInfer)
                                    loopVar.IsMutable = Mutability.Mutable;
                            }
                        }
                        else
                        {
                            // The declared loop-var type is authoritative for the binding. It may
                            // legally differ from the iterator element type in base type (e.g.
                            // `for (let i : u64 in range(...))` over i64) and in mutability (e.g.
                            // `let x : mut T` over immutable-typed elements — the Event.receivers
                            // pattern). Element-mutability enforcement is left to the receiver
                            // checks on the declared type.
                            iterItemSymbol = AddLocalDeclaration(decl);
                        }

                        // prepare begin label
                        var beginLabel = CreateLabel();
                        var endLabel = CreateLabel();
                        AddInstruction(new NopInstuction(forStatement.Declaration!.SourceLocation).WithLabel(beginLabel));
                        CodeContainerData.CurrentWhileLoop.Push(new CurrentWhileLoopInfo(beginLabel, endLabel));

                        // call .next on IIterator
                        var nextMethodSymbol = Model.ResolveSymbol(iteratorSymbol.TypeInfo.WithMutability(Mutability.Auto).FullName() + ".next", scope: this) as FunctionSymbol;
                        if (nextMethodSymbol == null)
                            throw new BabyPenguinException($"Can't resolve 'next' method of iterator type '{iteratorSymbol.TypeInfo.FullName()}'", forStatement.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                        var nextMethodImplSymbol = AllocTempSymbol(nextMethodSymbol.TypeInfo, forStatement.Expression!.SourceLocation);
                        AddInstruction(new ReadMemberInstruction(forStatement.Declaration!.SourceLocation, nextMethodSymbol, iteratorSymbol, nextMethodImplSymbol, false));

                        // .next result should be an Option
                        var nextResult = AllocTempSymbol(nextMethodSymbol.ReturnTypeInfo, forStatement.Expression.SourceLocation);
                        AddInstruction(new FunctionCallInstruction(forStatement.Declaration!.SourceLocation, nextMethodImplSymbol, [iteratorSymbol], nextResult));
                        var optionValueSymbol = Model.ResolveSymbol(nextResult.TypeInfo.FullName() + "._value");
                        if (optionValueSymbol == null)
                            throw new BabyPenguinException($"Cant resolve symbol '{nextResult.TypeInfo.FullName()}._value'", forStatement.Expression.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);

                        // compare Option value is none
                        var tempRightVar = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), forStatement.Expression.SourceLocation);
                        var tempLeftVar = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), forStatement.Expression.SourceLocation);
                        AddInstruction(new ReadMemberInstruction(forStatement.Declaration!.SourceLocation, optionValueSymbol, nextResult, tempLeftVar, false));
                        var noneEnumValue = (nextResult.TypeInfo.TypeNode as IEnumNode)?.EnumDeclarations.Find(i => i.Name == "none")?.Value;
                        if (noneEnumValue == null)
                            throw new BabyPenguinException($"Can't resolve 'none' enum value of type '{nextResult.TypeInfo.FullName()}'", forStatement.Expression.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                        AddInstruction(new AssignLiteralToSymbolInstruction(forStatement.Declaration!.SourceLocation, tempRightVar, Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), noneEnumValue.ToString()!));
                        var condVar = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), forStatement.Expression.SourceLocation);
                        AddInstruction(new BinaryOperationInstruction(forStatement.Declaration!.SourceLocation, BinaryOperatorEnum.Equal, tempLeftVar, tempRightVar, condVar));

                        // loop body
                        AddInstruction(new GotoInstruction(forStatement.Declaration!.SourceLocation, endLabel, condVar, true));
                        AddInstruction(new ReadEnumInstruction(forStatement.Declaration!.SourceLocation, nextResult, iterItemSymbol));
                        AddStatement(forStatement.BodyStatement!);
                        AddInstruction(new GotoInstruction(forStatement.SourceLocation.EndLocation, beginLabel));

                        CodeContainerData.CurrentWhileLoop.Pop();
                        AddInstruction(new NopInstuction(forStatement.SourceLocation.EndLocation).WithLabel(endLabel));
                        break;
                    }
                case Statement.Type.ReturnStatement:
                    {
                        var returnStatement = item.ReturnStatement!;
                        ReturnStatus? returnStatus = returnStatement.ReturnType switch
                        {
                            ReturnStatement.ReturnTypeEnum.Normal => null,
                            ReturnStatement.ReturnTypeEnum.YieldNotFinished => ReturnStatus.YieldNotFinished,
                            ReturnStatement.ReturnTypeEnum.YieldFinished => ReturnStatus.YieldFinished,
                            ReturnStatement.ReturnTypeEnum.Blocked => ReturnStatus.Blocked,
                            _ => throw new NotImplementedException(),
                        };
                        if (returnStatement.ReturnExpression != null)
                        {
                            var returnVar = AddExpression(returnStatement.ReturnExpression, false);
                            // The return value is stored into the declared return
                            // type's slot (F7): an immutable reference value may not
                            // be returned from a `-> mut T` function.
                            CheckReturnMutability(returnVar, returnStatement.ReturnExpression,
                                returnStatement.ReturnExpression.SourceLocation);
                            if (returnVar.TypeInfo != ReturnTypeInfo)
                            {
                                if (returnVar.TypeInfo.IsVoidType && (this as IFunction)?.IsGenerator == true)
                                {
                                    AddInstruction(new ReturnInstruction(item.SourceLocation, null, returnStatus ?? ReturnStatus.Finished));
                                }
                                else
                                {
                                    var temp = AllocTempSymbol(ReturnTypeInfo, returnStatement.SourceLocation);
                                    AddAssignmentExpression(new(returnVar), temp, false, null, returnStatement.SourceLocation,
                                        returnStatement.ReturnExpression);
                                    returnVar = temp;
                                    AddInstruction(new ReturnInstruction(item.SourceLocation, returnVar, returnStatus ?? ReturnStatus.YieldFinished));
                                }
                            }
                            else
                            {
                                AddInstruction(new ReturnInstruction(item.SourceLocation, returnVar, returnStatus ?? ReturnStatus.YieldFinished));
                            }
                        }
                        else
                        {
                            AddInstruction(new ReturnInstruction(item.SourceLocation, null, returnStatus ?? ReturnStatus.Finished));
                        }
                        break;
                    }
                case Statement.Type.JumpStatement:
                    {
                        var jumpStatement = item.JumpStatement!;
                        if (jumpStatement.JumpType == JumpStatement.Type.Break)
                        {
                            if (CodeContainerData.CurrentWhileLoop.Count == 0)
                                throw new BabyPenguinException("Break statement outside of while loop", jumpStatement.SourceLocation, code: ErrorCode.E_LOOP_CONTEXT);
                            var currentWhileLoop = CodeContainerData.CurrentWhileLoop.Peek();
                            if (jumpStatement.BreakExpression != null && currentWhileLoop.BreakValueSymbol != null)
                            {
                                AddExpression(jumpStatement.BreakExpression, false, currentWhileLoop.BreakValueSymbol);
                            }
                            AddInstruction(new GotoInstruction(item.SourceLocation, currentWhileLoop.EndLabel));
                        }
                        else if (jumpStatement.JumpType == JumpStatement.Type.Continue)
                        {
                            if (CodeContainerData.CurrentWhileLoop.Count == 0)
                                throw new BabyPenguinException("Continue statement outside of while loop", jumpStatement.SourceLocation, code: ErrorCode.E_LOOP_CONTEXT);
                            var currentWhileLoop = CodeContainerData.CurrentWhileLoop.Peek();
                            AddInstruction(new GotoInstruction(item.SourceLocation, currentWhileLoop.BeginLabel));
                        }
                        else
                            throw new NotImplementedException();
                        break;
                    }
                case Statement.Type.YieldStatement:
                    {
                        var yieldStatement = item.YieldStatement!;
                        if (yieldStatement.YieldExpression == null)
                        {
                            if (this.ReturnTypeInfo.IsVoidType)
                                AddInstruction(new ReturnInstruction(item.SourceLocation, null, ReturnStatus.YieldNotFinished));
                            else throw new BabyPenguinException($"Yield statement without an expression requires function return type to be void, but got '{ReturnTypeInfo}'", yieldStatement.SourceLocation, code: ErrorCode.E_YIELD_CONTEXT);
                        }
                        else
                        {
                            var returnVar = AddExpression(yieldStatement.YieldExpression, false);
                            if (ReturnTypeInfo.TypeNode?.GenericType?.FullName() != "__builtin.IGenerator<?>")
                                throw new BabyPenguinException($"This yield statement requires function return type to be IGenerator<?>, but got '{ReturnTypeInfo}'", yieldStatement.SourceLocation, code: ErrorCode.E_YIELD_CONTEXT);

                            var returnType = ReturnTypeInfo.TypeNode.GenericType.GenericArguments.First();
                            if (returnType == null)
                                throw new BabyPenguinException($"This yield statement requires function return type to be IGenerator<?>, but got '{ReturnTypeInfo}'", yieldStatement.SourceLocation, code: ErrorCode.E_YIELD_CONTEXT);

                            if (returnVar.TypeInfo.CanImplicitlyCastTo(returnType))
                            {
                                var temp = AllocTempSymbol(returnType, yieldStatement.SourceLocation);
                                AddAssignmentExpression(new(returnVar), temp, false, null, yieldStatement.SourceLocation);
                                returnVar = temp;
                            }
                            else
                                throw new BabyPenguinException($"The function return type is {ReturnTypeInfo.FullName()}, but yield returns '{returnVar.TypeInfo.FullName()}'", yieldStatement.SourceLocation, code: ErrorCode.E_YIELD_CONTEXT);
                            AddInstruction(new ReturnInstruction(item.SourceLocation, returnVar, ReturnStatus.YieldNotFinished));
                        }

                        break;
                    }
                case Statement.Type.SignalStatement:
                    {
                        var signalStatement = item.SignalStatement!;
                        var signalValue = AddExpression(signalStatement.SignalExpression!, false);
                        if (signalValue.TypeInfo.IsIntType)
                        {
                            AddInstruction(new SignalInstruction(item.SourceLocation, signalValue, null));
                        }
                        else
                        {
                            throw new BabyPenguinException($"Signal statement requires an integer type, but got '{signalValue.TypeInfo}'", signalStatement.SourceLocation, code: ErrorCode.E_EVENT_INVALID);
                        }
                    }
                    break;
                case Statement.Type.TryStatement:
                    {
                        var tryStatement = item.TryStatement!;
                        var catchDecl = tryStatement.CatchDeclaration!;
                        if (catchDecl.InitializeExpression != null)
                            throw new BabyPenguinException("catch variable declaration cannot have an initializer", catchDecl.SourceLocation, code: ErrorCode.E_PARSE);
                        if (catchDecl.TypeSpecifier != null && catchDecl.TypeSpecifier.Name != "__builtin.RuntimeError")
                            throw new BabyPenguinException($"Catch variable must be of type __builtin.RuntimeError, but got '{catchDecl.TypeSpecifier.Name}'", catchDecl.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);

                        // Registered by pass 03; the fallback covers containers that
                        // skipped elaboration (defensive — same registration as there).
                        var catchVar = Model.ResolveShortSymbol(catchDecl.Name, scope: this, requireSymbolTypeInferred: false, expressionScopeId: tryStatement.CatchScopeId, referenceLocation: catchDecl.SourceLocation)
                            ?? AddVariableSymbol(catchDecl.Name, true, new Or<string, IType>("__builtin.RuntimeError"), catchDecl.SourceLocation, null, false, catchDecl, declaringScopeId: tryStatement.CatchScopeId);

                        var startIndex = Instructions.Count;
                        AddStatement(tryStatement.TryBlock!);
                        // Normal path: skip the handler.
                        var endLabel = CreateLabel();
                        AddInstruction(new GotoInstruction(item.SourceLocation, endLabel));
                        var handlerIndex = Instructions.Count;
                        // The handler body: the runtime has already stored the error
                        // object into the catch variable's register before jumping here.
                        AddStatement(tryStatement.CatchBlock!);
                        AddInstruction(new NopInstuction(item.SourceLocation.EndLocation).WithLabel(endLabel));

                        CodeContainerData.CatchRegions.Add(new SemanticCatchRegion(startIndex, handlerIndex, catchVar));
                        break;
                    }
                case Statement.Type.ConnectStatement:
                    {
                        // connect(src, sink): wire a source into an input port.
                        // The sink is a port member access (`f.x` / `this.x`) or
                        // a bare MultiInput binding; the source is an output
                        // port (fan-out hub subscribe), a channel-typed
                        // expression, an Event (broadcast hub wire), a mut
                        // variable net (implicit wire), or this module's own
                        // input (a passthrough line).
                        var conn = item.ConnectStatement!;
                        if (this is not IFunction connFunc
                            || (!connFunc.Name.StartsWith(BabyPenguin.SemanticPass.SemanticScopingPass.ConstructPrefix)
                                && !connFunc.Name.StartsWith(BabyPenguin.SemanticPass.SemanticScopingPass.ClassConstructPrefix)))
                            throw new BabyPenguinException("connect is only allowed inside a construct block", item.SourceLocation, code: ErrorCode.E_EVENT_INVALID);

                        ISymbol ownerSym;
                        ISymbol sinkMember;
                        PortMeta? sinkMeta;
                        ISymbol? bareMultiInputSym = null;
                        if (conn.Sink is MemberAccessExpression sinkMa)
                        {
                            ownerSym = AddExpression(sinkMa.BaseExpression!, false);
                            ResolveMemberAccessExpressionSymbol(sinkMa, out _, out sinkMember!);
                            sinkMeta = PortRegistry.Find(ownerSym.TypeInfo.WithMutability(Mutability.Auto).FullName(), sinkMember.Name);
                        }
                        else if (TryResolveBareMultiInput(conn.Sink!, out bareMultiInputSym))
                        {
                            // A bare MultiInput binding as the sink (top-level
                            // `let mi` / `this.mi` field): connect registers a
                            // source view on it, same as the port form.
                            ownerSym = bareMultiInputSym;
                            sinkMember = bareMultiInputSym;
                            sinkMeta = null;
                        }
                        else
                        {
                            throw new BabyPenguinException($"connect sink must be a port member access or a MultiInput, but got '{conn.Sink.BuildText()}'", item.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                        }

                        // An output SINK is a passthrough line (connect(inner.y,
                        // this.y)): this output's hub becomes the source hub
                        // itself — one driver, transparent forwarding. The source
                        // is read RAW (a port member access yields its hub object,
                        // not the bare-read payload).
                        if (sinkMeta != null && !sinkMeta.IsInput)
                        {
                            DriverRegistry.AddWireDriver(ownerSym.TypeInfo.WithMutability(Mutability.Auto).FullName(), sinkMember.Name, item.SourceLocation);
                            var hubRef = ReadSourceRaw(conn.Source!, item.SourceLocation);
                            AddInstruction(new WriteMemberInstruction(item.SourceLocation, sinkMember, hubRef, ownerSym));
                            break;
                        }

                        // Input sink bookkeeping for the static topology checks:
                        // multi-driver detection (an input has exactly one
                        // connect) and the unconnected-input audit pool with
                        // this construct's module instantiations. The key is
                        // resolved from the base expression's DECLARATION
                        // symbol (AddExpression yields temp registers), so
                        // connect sites and `let` declarations agree.
                        if (sinkMeta != null && sinkMeta.IsInput)
                        {
                            ISymbol keyOwner;
                            if (conn.Sink is MemberAccessExpression recMa
                                && recMa.BaseExpression!.GetEffectiveExpression() is PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } recBase)
                            {
                                keyOwner = Model.ResolveShortSymbol(recBase.Identifier!.Name, s => !s.IsFunction, scope: this, referenceLocation: recBase.SourceLocation) ?? ownerSym;
                            }
                            else
                            {
                                keyOwner = ownerSym;
                            }
                            keyOwner = keyOwner is MutableSymbolProxy keyProxy ? keyProxy.Symbol : keyOwner;
                            CodeContainerData.ConnectedInputSinks.Add((keyOwner.FullName() + "." + sinkMember.Name, item.SourceLocation));
                        }

                        // ---- source wiring ----
                        ISymbol wiredSym;
                        if (conn.Source!.GetEffectiveExpression() is MemberAccessExpression srcInMa
                            && IsPortMemberAccess(srcInMa, out _, out var srcPortMember, out var srcPortMeta)
                            && srcPortMeta.IsInput)
                        {
                            // Own input passthrough: connect(this.x, inner.x).
                            // Someone else's input is a permission violation.
                            if (srcInMa.BaseExpression is not PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } srcBase
                                || srcBase.Identifier!.Name != "this")
                                throw new BabyPenguinException($"Cannot use input port '{srcPortMember.Name}' of another module as a connect source — inputs are wired, not read", item.SourceLocation, code: ErrorCode.E_MUTABILITY);
                            wiredSym = EmitInputPassthrough(item.SourceLocation, srcPortMember, srcPortMeta);
                        }
                        else if (conn.Source is MemberAccessExpression srcMa
                            && TryResolveOutputHubSubscribe(srcMa, out var instanceSym, out var portFieldSymbol, out var subscribeSymbol, out var wireType))
                        {
                            // An output port carries a fan-out hub: subscribe()
                            // grants THIS input its own wire (independent
                            // delivery cursor — repeated connects fan out).
                            // hubTemp = f1.y (the _Fanout hub object)
                            var hubType = Model.ResolveType("__builtin._Fanout<" + portFieldSymbol.TypeInfo.GenericArguments.First().WithMutability(Mutability.Auto).FullName() + ">")
                                ?? throw new BabyPenguinException("Cant resolve _Fanout type", item.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                            var hubTemp = AllocTempSymbol(hubType.WithMutability(Mutability.Mutable), item.SourceLocation);
                            AddInstruction(new ReadMemberInstruction(item.SourceLocation, portFieldSymbol, instanceSym, hubTemp, false));
                            // wireTemp = hubTemp.subscribe()
                            var wireTemp = AllocTempSymbol(wireType, item.SourceLocation);
                            var methodRef = AllocTempSymbol(subscribeSymbol.TypeInfo, item.SourceLocation);
                            AddInstruction(new ReadMemberInstruction(item.SourceLocation, subscribeSymbol, hubTemp, methodRef, true));
                            AddInstruction(new FunctionCallInstruction(item.SourceLocation, methodRef, [], wireTemp));
                            wiredSym = wireTemp;
                        }
                        else if (TryEmitEventWire(item.SourceLocation, conn.Source, out var eventWire))
                        {
                            // An Event source: connect(ev, f.x) grants the input
                            // a permanent wire fed by every emit (broadcast hub,
                            // independent cursor per connected input).
                            wiredSym = eventWire;
                        }
                        else if (TryEmitNetSource(item.SourceLocation, conn.Source, out var netWire))
                        {
                            // mut variable net: connect(x, f.in) — a hidden
                            // _Fanout hub seeded with the variable's current
                            // value; assignment compilation writes through to it.
                            wiredSym = netWire;
                        }
                        else
                        {
                            // Any other channel-typed expression binds directly.
                            wiredSym = AddExpression(conn.Source!, false);
                        }

                        // A MultiInput sink aggregates N sources: connect
                        // registers the source view (mi.add(view)) instead of
                        // rebinding the field — `wait mi` then returns the next
                        // transaction across every registered source.
                        if (sinkMember.TypeInfo.TypeNode?.GenericType?.FullName() == "__builtin.MultiInput<?>")
                        {
                            var payloadType = sinkMember.TypeInfo.GenericArguments.First();
                            var sourceViewType = Model.ResolveType("__builtin.ISource<" + payloadType.WithMutability(Mutability.Auto).FullName() + ">")
                                ?? throw new BabyPenguinException("Cant resolve ISource type", item.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                            if (!wiredSym.TypeInfo.CanImplicitlyCastTo(sourceViewType.WithMutability(Mutability.Mutable)))
                                throw new BabyPenguinException($"connect: cannot wire source of type '{wiredSym.TypeInfo.FullName()}' into '{sinkMember.TypeInfo.FullName()}'", item.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                            var viewSym = AllocTempSymbol(sourceViewType.WithMutability(Mutability.Mutable), item.SourceLocation);
                            AddCastExpression(new(wiredSym), viewSym, item.SourceLocation);

                            ISymbol miSym;
                            if (bareMultiInputSym != null)
                            {
                                miSym = bareMultiInputSym;
                            }
                            else
                            {
                                miSym = AllocTempSymbol(sinkMember.TypeInfo.WithMutability(Mutability.Mutable), item.SourceLocation);
                                AddInstruction(new ReadMemberInstruction(item.SourceLocation, sinkMember, ownerSym, miSym, false));
                            }
                            var addSymbol = Model.ResolveSymbol($"{sinkMember.TypeInfo.WithMutability(Mutability.Auto).FullName()}.add", predicate: i => i.IsFunction, checkImportedNamespaces: false)
                                ?? throw new BabyPenguinException($"Cant resolve 'add' method of type '{sinkMember.TypeInfo.FullName()}'", item.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            var addRef = AllocTempSymbol(addSymbol.TypeInfo, item.SourceLocation);
                            AddInstruction(new ReadMemberInstruction(item.SourceLocation, addSymbol, miSym, addRef, true));
                            // The fat pointer carries the MultiInput as its owner; the VM
                            // prepends it as `this`, so only the source view is passed.
                            AddInstruction(new FunctionCallInstruction(item.SourceLocation, addRef, [viewSym], null));
                            break;
                        }

                        // A passthrough input sink (its field holds a _LateSource
                        // relay): the outer connect BINDS the source into the
                        // relay instead of overwriting the field — the inner
                        // wiring already references the relay.
                        if (sinkMeta != null && sinkMeta.IsInput
                            && PassthroughRegistry.Find(ownerSym.TypeInfo.WithMutability(Mutability.Auto).FullName(), sinkMember.Name))
                        {
                            var payloadAuto = sinkMeta.PayloadType.WithMutability(Mutability.Auto);
                            var chanType = Model.ResolveType($"__builtin.IChannel<{payloadAuto.FullName()}>")
                                ?? throw new BabyPenguinException($"Cant resolve __builtin.IChannel<{payloadAuto.FullName()}>", item.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                            var viewSym = AllocTempSymbol(chanType.WithMutability(Mutability.Mutable), item.SourceLocation);
                            AddCastExpression(new(wiredSym), viewSym, item.SourceLocation);
                            var curSym = AllocTempSymbol(sinkMember.TypeInfo, item.SourceLocation);
                            AddInstruction(new ReadMemberInstruction(item.SourceLocation, sinkMember, ownerSym, curSym, false));
                            var bindSymbol = Model.ResolveSymbol($"__builtin._LateSource<{payloadAuto.FullName()}>.bind")
                                ?? throw new BabyPenguinException($"Cant resolve __builtin._LateSource<{payloadAuto.FullName()}>.bind", item.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            var bindRef = AllocTempSymbol(bindSymbol.TypeInfo, item.SourceLocation);
                            AddInstruction(new ReadMemberInstruction(item.SourceLocation, bindSymbol, curSym, bindRef, true));
                            AddInstruction(new FunctionCallInstruction(item.SourceLocation, bindRef, [viewSym], null));
                            break;
                        }

                        if (!wiredSym.TypeInfo.CanImplicitlyCastTo(sinkMember.TypeInfo))
                            throw new BabyPenguinException($"connect: cannot wire source of type '{wiredSym.TypeInfo.FullName()}' into '{sinkMember.TypeInfo.FullName()}'", item.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                        AddInstruction(new WriteMemberInstruction(item.SourceLocation, sinkMember, wiredSym, ownerSym));
                        break;
                    }
                default:
                    throw new NotImplementedException();
            }
        }

        /// <summary>
        /// If a connect source is an OUTPUT port member access (`f1.y`), resolve
        /// the hub owner instance, the hub's subscribe() method symbol and the
        /// per-subscriber wire type (mut LatestChannel&lt;T&gt;). Returns false for
        /// any other source shape (plain channels bind directly).
        /// </summary>
        private bool TryResolveOutputHubSubscribe(MemberAccessExpression srcMa, out ISymbol instanceSym, out ISymbol portFieldSymbol, out ISymbol subscribeSymbol, out IType wireType)
        {
            instanceSym = null!;
            portFieldSymbol = null!;
            subscribeSymbol = null!;
            wireType = null!;
            try
            {
                ResolveMemberAccessExpressionSymbol(srcMa, out var ownerType, out var member);
                if (ownerType == null) return false;
                var meta = PortRegistry.Find(ownerType.WithMutability(Mutability.Auto).FullName(), member.Name);
                if (meta == null || meta.IsInput) return false;

                instanceSym = AddExpression(srcMa.BaseExpression!, false);
                portFieldSymbol = member;
                var payloadAuto = meta.PayloadType.WithMutability(Mutability.Auto);
                subscribeSymbol = Model.ResolveSymbol($"__builtin._Fanout<{payloadAuto.FullName()}>.subscribe")
                    ?? throw new BabyPenguinException($"Cant resolve __builtin._Fanout<{payloadAuto.FullName()}>.subscribe", srcMa.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                var latestType = Model.ResolveType($"__builtin.LatestChannel<{payloadAuto.FullName()}>")
                    ?? throw new BabyPenguinException($"Cant resolve __builtin.LatestChannel<{payloadAuto.FullName()}>", srcMa.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                wireType = latestType.WithMutability(Mutability.Mutable);
                return true;
            }
            catch (BabyPenguinException)
            {
                return false;
            }
        }

        /// <summary>
        /// A bare identifier sink that names a MultiInput binding (top-level
        /// `let mi : mut MultiInput&lt;T&gt;`) — connect(src, mi) registers a
        /// source view on it without member-access syntax. Returns false for
        /// any other sink shape.
        /// </summary>
        private bool TryResolveBareMultiInput(ISyntaxExpression sink, out ISymbol miSym)
        {
            miSym = null!;
            if (sink.GetEffectiveExpression() is not PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } pe)
                return false;
            var sym = Model.ResolveShortSymbol(pe.Identifier!.Name, s => !s.IsClassMember, scope: this, expressionScopeId: pe.ScopeId, referenceLocation: pe.SourceLocation);
            if (sym == null) return false;
            if (sym.TypeInfo.TypeNode?.GenericType?.FullName() != "__builtin.MultiInput<?>")
                return false;
            miSym = sym;
            return true;
        }

        /// <summary>
        /// An Event source (connect(ev, f.x)): grants the input a permanent
        /// wire fed by every emit — ev.connect_wire() returns a fresh
        /// LatestChannel registered on the event (fan-out with independent
        /// cursors, like an output hub). Returns false for non-Event sources.
        /// </summary>
        private bool TryEmitEventWire(SourceLocation location, ISyntaxExpression source, out ISymbol wireSym)
        {
            wireSym = null!;
            IType sourceType;
            try
            {
                sourceType = ResolveExpressionType(source);
            }
            catch (BabyPenguinException)
            {
                return false;
            }
            if (sourceType.TypeNode?.GenericType?.FullName() != "__builtin.Event<?>")
                return false;

            var payload = sourceType.GenericArguments.First().WithMutability(Mutability.Auto);
            var evSym = AddExpression(source, false);
            var connectWireSymbol = Model.ResolveSymbol($"__builtin.Event<{payload.FullName()}>.connect_wire")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.Event<{payload.FullName()}>.connect_wire", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var methodRef = AllocTempSymbol(connectWireSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, connectWireSymbol, evSym, methodRef, true));
            var latestType = Model.ResolveType($"__builtin.LatestChannel<{payload.FullName()}>")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.LatestChannel<{payload.FullName()}>", location, code: ErrorCode.E_RESOLVE_TYPE);
            wireSym = AllocTempSymbol(latestType.WithMutability(Mutability.Mutable), location);
            AddInstruction(new FunctionCallInstruction(location, methodRef, [], wireSym));
            return true;
        }

        /// <summary>
        /// Detect a member access that lands on a declared RTL port (input or
        /// output) and resolve its owner type / field symbol / direction meta.
        /// Purely symbolic — emits nothing.
        /// </summary>
        private bool IsPortMemberAccess(MemberAccessExpression exp, out IType ownerType, out ISymbol memberSym, out PortMeta meta)
        {
            ownerType = null!;
            memberSym = null!;
            meta = null!;
            try
            {
                ResolveMemberAccessExpressionSymbol(exp, out var ot, out var m);
                if (ot == null || m == null) return false;
                var fm = PortRegistry.Find(ot.WithMutability(Mutability.Auto).FullName(), m.Name);
                if (fm == null) return false;
                ownerType = ot;
                memberSym = m;
                meta = fm;
                return true;
            }
            catch (BabyPenguinException)
            {
                return false;
            }
        }

        /// <summary>
        /// Read a connect source RAW: a port member access yields its channel
        /// object (hub / relay), anything else goes through normal expression
        /// binding. Bare port reads (payload slot) do not apply here.
        /// </summary>
        private ISymbol ReadSourceRaw(ISyntaxExpression source, SourceLocation location)
        {
            if (source.GetEffectiveExpression() is MemberAccessExpression ma
                && IsPortMemberAccess(ma, out _, out var member, out _))
            {
                var ownerSym = AddExpression(ma.BaseExpression!, false);
                var tmp = AllocTempSymbol(member.TypeInfo, location);
                AddInstruction(new ReadMemberInstruction(location, member, ownerSym, tmp, false));
                return tmp;
            }
            return AddExpression(source, false);
        }

        /// <summary>
        /// Input passthrough (connect(this.x, inner.x), class construct): the
        /// input field is rebound to a _LateSource relay initialized with the
        /// field's current channel (default or never-source); the sink is then
        /// wired to the relay. The OUTER connect later calls relay.bind(real)
        /// (dispatched via PassthroughRegistry) — it runs after this construct,
        /// when the enclosing instance's own input gets connected.
        /// </summary>
        private ISymbol EmitInputPassthrough(SourceLocation location, ISymbol portFieldSymbol, PortMeta meta)
        {
            var thisSym = Model.ResolveShortSymbol("this", scope: this)
                ?? throw new BabyPenguinException("Cant resolve 'this' in construct block", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var className = thisSym.TypeInfo.WithMutability(Mutability.Auto).FullName();
            if (PassthroughRegistry.Find(className, portFieldSymbol.Name))
                throw new BabyPenguinException($"Input port '{portFieldSymbol.Name}' of '{className}' already has a passthrough line; fan-out from a passed-through input is not supported", location, code: ErrorCode.E_TYPE_MISMATCH);
            PassthroughRegistry.Register(className, portFieldSymbol.Name);

            var payloadAuto = meta.PayloadType.WithMutability(Mutability.Auto);
            var lateType = Model.ResolveType($"__builtin._LateSource<{payloadAuto.FullName()}>")
                ?? throw new BabyPenguinException($"Cant resolve __builtin._LateSource<{payloadAuto.FullName()}>", location, code: ErrorCode.E_RESOLVE_TYPE);
            var lateSym = AllocTempSymbol(lateType.WithMutability(Mutability.Mutable), location);
            AddInstruction(new NewInstanceInstruction(location, lateSym));
            var ctorSymbol = Model.ResolveSymbol($"__builtin._LateSource<{payloadAuto.FullName()}>.new")
                ?? throw new BabyPenguinException($"Cant resolve __builtin._LateSource<{payloadAuto.FullName()}>.new", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            AddInstruction(new FunctionCallInstruction(location, ctorSymbol, [lateSym], null));

            // relay.bind(<current this.x view>) — keeps a declared default
            // live until the outer connect replaces it with the real source.
            var chanType = Model.ResolveType($"__builtin.IChannel<{payloadAuto.FullName()}>")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.IChannel<{payloadAuto.FullName()}>", location, code: ErrorCode.E_RESOLVE_TYPE);
            var curSym = AllocTempSymbol(portFieldSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, portFieldSymbol, thisSym, curSym, false));
            var curView = AllocTempSymbol(chanType.WithMutability(Mutability.Mutable), location);
            AddCastExpression(new(curSym), curView, location);
            var bindSymbol = Model.ResolveSymbol($"__builtin._LateSource<{payloadAuto.FullName()}>.bind")
                ?? throw new BabyPenguinException($"Cant resolve __builtin._LateSource<{payloadAuto.FullName()}>.bind", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var bindRef = AllocTempSymbol(bindSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, bindSymbol, lateSym, bindRef, true));
            AddInstruction(new FunctionCallInstruction(location, bindRef, [curView], null));

            // Rebind the own field so the module body's waits also go through
            // the relay (late-bound, re-read on every poll).
            AddInstruction(new WriteMemberInstruction(location, portFieldSymbol, lateSym, thisSym));
            return lateSym;
        }

        /// <summary>
        /// Mut variable net source (connect(x, f.in) / connect(this.f, ...)):
        /// lazily materializes the hidden _Fanout hub (created + seeded with
        /// the variable's current value on first use in this construct), then
        /// subscribes a fresh wire from it. Returns false when the source is
        /// not a netted variable.
        /// </summary>
        private bool TryEmitNetSource(SourceLocation location, ISyntaxExpression source, out ISymbol wireSym)
        {
            wireSym = null!;
            ISymbol? varSym = null;
            MemberAccessExpression? fieldForm = null;
            var eff = source.GetEffectiveExpression();
            if (eff is PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } pe)
            {
                varSym = Model.ResolveShortSymbol(pe.Identifier!.Name, s => !s.IsClassMember, scope: this, referenceLocation: pe.SourceLocation);
            }
            else if (eff is MemberAccessExpression ma
                && ma.BaseExpression is PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } bpe
                && bpe.Identifier!.Name == "this")
            {
                fieldForm = ma;
                ResolveMemberAccessExpressionSymbol(ma, out _, out var fieldMember);
                varSym = fieldMember;
            }
            varSym = varSym is MutableSymbolProxy proxy ? proxy.Symbol : varSym;
            if (varSym == null || !Model.VariableNets.TryGetValue(varSym, out var hubSym))
                return false;

            var payload = hubSym.TypeInfo.GenericArguments.First().WithMutability(Mutability.Auto);
            var hubMutableType = hubSym.TypeInfo.WithMutability(Mutability.Mutable);
            var hubSymResolved = Model.ResolveSymbol($"__builtin._Fanout<{payload.FullName()}>.new")
                ?? throw new BabyPenguinException($"Cant resolve __builtin._Fanout<{payload.FullName()}>.new", location, code: ErrorCode.E_RESOLVE_SYMBOL);

            if (CodeContainerData.InitializedNets.Add(hubSym))
            {
                // hub = new _Fanout<T>()
                var hubTmp = AllocTempSymbol(hubMutableType, location);
                AddInstruction(new NewInstanceInstruction(location, hubTmp));
                AddInstruction(new FunctionCallInstruction(location, hubSymResolved, [hubTmp], null));
                WriteNetHub(location, hubSym, hubTmp);
                // seed: the variable's connect-time value becomes the hub's
                // deliverable seed (Q3: connect-time initial value counts as
                // one delivery — a subscriber's first wait wakes at time 0;
                // the first real assignment transaction supersedes it).
                var curVal = AllocTempSymbol(varSym.TypeInfo.WithMutability(Mutability.Auto), location);
                if (fieldForm != null)
                {
                    var thisSym = Model.ResolveShortSymbol("this", scope: this)
                        ?? throw new BabyPenguinException("Cant resolve 'this' in construct block", location, code: ErrorCode.E_RESOLVE_SYMBOL);
                    AddInstruction(new ReadMemberInstruction(location, varSym, thisSym, curVal, false));
                }
                else
                {
                    AddInstruction(new AssignmentInstruction(location, varSym, curVal));
                }
                var deliverSym = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), location);
                AddInstruction(new AssignLiteralToSymbolInstruction(location, deliverSym, Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), "true"));
                var setSeedSymbol = Model.ResolveSymbol($"__builtin._Fanout<{payload.FullName()}>.set_seed")
                    ?? throw new BabyPenguinException($"Cant resolve __builtin._Fanout<{payload.FullName()}>.set_seed", location, code: ErrorCode.E_RESOLVE_SYMBOL);
                var seedRef = AllocTempSymbol(setSeedSymbol.TypeInfo, location);
                AddInstruction(new ReadMemberInstruction(location, setSeedSymbol, hubTmp, seedRef, true));
                AddInstruction(new FunctionCallInstruction(location, seedRef, [curVal, deliverSym], null));
            }

            // hub object back into a temp, then subscribe a fresh wire.
            var hubRead = AllocTempSymbol(hubMutableType, location);
            ReadNetHub(location, hubSym, hubRead);
            var subscribeSymbol = Model.ResolveSymbol($"__builtin._Fanout<{payload.FullName()}>.subscribe")
                ?? throw new BabyPenguinException($"Cant resolve __builtin._Fanout<{payload.FullName()}>.subscribe", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var latestType = Model.ResolveType($"__builtin.LatestChannel<{payload.FullName()}>")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.LatestChannel<{payload.FullName()}>", location, code: ErrorCode.E_RESOLVE_TYPE);
            var methodRef = AllocTempSymbol(subscribeSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, subscribeSymbol, hubRead, methodRef, true));
            wireSym = AllocTempSymbol(latestType.WithMutability(Mutability.Mutable), location);
            AddInstruction(new FunctionCallInstruction(location, methodRef, [], wireSym));
            return true;
        }

        /// <summary>Store the freshly created hub object into its variable
        /// (namespace-level net) or field (class-field net).</summary>
        private void WriteNetHub(SourceLocation location, ISymbol hubSym, ISymbol value)
        {
            if (hubSym.IsClassMember)
            {
                var thisSym = Model.ResolveShortSymbol("this", scope: this)
                    ?? throw new BabyPenguinException("Cant resolve 'this' in construct block", location, code: ErrorCode.E_RESOLVE_SYMBOL);
                AddInstruction(new WriteMemberInstruction(location, hubSym, value, thisSym));
            }
            else
            {
                AddInstruction(new AssignmentInstruction(location, value, hubSym));
            }
        }

        /// <summary>Read the hub object (per receiver for field nets).</summary>
        private void ReadNetHub(SourceLocation location, ISymbol hubSym, ISymbol target, ISymbol? receiver = null)
        {
            if (hubSym.IsClassMember)
            {
                var thisSym = receiver ?? Model.ResolveShortSymbol("this", scope: this)
                    ?? throw new BabyPenguinException("Cant resolve 'this'", location, code: ErrorCode.E_RESOLVE_SYMBOL);
                AddInstruction(new ReadMemberInstruction(location, hubSym, thisSym, target, false));
            }
            else
            {
                AddInstruction(new AssignmentInstruction(location, hubSym, target));
            }
        }

        /// <summary>Emit `channel.write(value)` through the ISink interface.</summary>
        private void EmitChannelWriteCall(SourceLocation location, ISymbol channelSym, IType payloadAutoType, ISymbol valueSym)
        {
            var writeSym = Model.ResolveSymbol($"__builtin.ISink<{payloadAutoType.FullName()}>.write")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.ISink<{payloadAutoType.FullName()}>.write", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var methodRef = AllocTempSymbol(writeSym.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, writeSym, channelSym, methodRef, true));
            AddInstruction(new FunctionCallInstruction(location, methodRef, [valueSym], null));
        }

        /// <summary>
        /// Assignment hook for implicit nets: after `x = v` (or `obj.f = v`)
        /// writes the variable, also deliver v to the net hub so connected
        /// inputs observe the new value. No-op for non-netted symbols.
        /// </summary>
        private void EmitNetWriteHook(ISymbol target, ISymbol? memberSym, ISymbol valueSym, SourceLocation location)
        {
            var key = memberSym ?? target;
            key = key is MutableSymbolProxy proxy ? proxy.Symbol : key;
            if (!Model.VariableNets.TryGetValue(key, out var hubSym)) return;

            var payload = hubSym.TypeInfo.GenericArguments.First().WithMutability(Mutability.Auto);
            var hubRead = AllocTempSymbol(hubSym.TypeInfo.WithMutability(Mutability.Mutable), location);
            ReadNetHub(location, hubSym, hubRead, receiver: memberSym != null ? target : null);
            EmitChannelWriteCall(location, hubRead, payload, valueSym);
        }

        /// <summary>
        /// Emit the do_wait dance on a future value: cast to the IFuture
        /// interface, fetch do_wait, call it into `to`.
        /// </summary>
        private void EmitFutureDoWait(ISymbol futureValueSym, ITypeNode futureInterfaceType, ISymbol to, SourceLocation location)
        {
            var futureSymbol = AllocTempSymbol(futureInterfaceType.ToType(Mutability.Mutable), location);
            AddCastExpression(new(futureValueSym), futureSymbol, location);
            var doWaitFuncSymbol = Model.ResolveSymbol($"{futureInterfaceType.FullName()}.do_wait", i => i.IsFunction) ??
                throw new BabyPenguinException($"Cant find do_wait function for future type '{futureInterfaceType.FullName()}'", location, code: ErrorCode.E_ASYNC_INVALID);
            var doWaitSymbol = AllocTempSymbol(doWaitFuncSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, doWaitFuncSymbol, futureSymbol, doWaitSymbol, true));
            AddInstruction(new FunctionCallInstruction(location, doWaitSymbol, [], to));
        }

        /// <summary>True for the ISink write/try_write interface methods.</summary>
        private static bool IsSinkWriteMethod(ISymbol member)
        {
            var parent = member.Parent as ITypeNode;
            return parent != null
                && parent.FullName().StartsWith("__builtin.ISink<")
                && (member.Name == "write" || member.Name == "try_write");
        }

        /// <summary>
        /// Bare port read (Q1: settle point): first park until propagation at
        /// the current simulation time has settled (the _sim_settled loop —
        /// one bare-wait per scheduler round, re-checked like every other
        /// parked waiter), then read the channel's CURRENT slot as the
        /// payload value (`f.y`, `this.x`). The slot always holds a value on
        /// seeded ports (declared default or type zero); a seedless channel
        /// that never delivered still raises the clear runtime error.
        /// Construct bodies may not read ports — a settle point is a
        /// suspension, and construct blocks must not wait.
        /// </summary>
        private void EmitPortSlotRead(ISymbol ownerSymbol, ISymbol portFieldSymbol, PortMeta meta, ISymbol to, SourceLocation location)
        {
            if (this is IFunction readFunc
                && (readFunc.Name.StartsWith(BabyPenguin.SemanticPass.SemanticScopingPass.ConstructPrefix)
                    || readFunc.Name.StartsWith(BabyPenguin.SemanticPass.SemanticScopingPass.ClassConstructPrefix)))
                throw new BabyPenguinException($"Cannot read port '{portFieldSymbol.Name}' inside a construct block — a port read is a settle point (it waits for the current time to settle), and construct bodies must not wait", location, code: ErrorCode.E_EVENT_INVALID);

            // 1. settle loop: park one delta at a time until the previous
            //    round carried no transaction activity and the current one
            //    is quiet so far. The observation counter changes the parked
            //    frame's fingerprint every round — without it the quiescence
            //    detector would see two identical signal-free snapshots and
            //    end the program before this reader ever observes a settled
            //    round.
            var settledSymbol = Model.ResolveSymbol("__builtin._sim_settled")
                ?? throw new BabyPenguinException("Cant resolve __builtin._sim_settled", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var settledVar = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), location);
            var spinType = Model.BasicTypeNodes.I64.ToType(Mutability.Immutable);
            var spinVar = AllocTempSymbol(spinType, location);
            var oneVar = AllocTempSymbol(spinType, location);
            AddInstruction(new AssignLiteralToSymbolInstruction(location, spinVar, spinType, "0"));
            AddInstruction(new AssignLiteralToSymbolInstruction(location, oneVar, spinType, "1"));
            var settleBegin = CreateLabel();
            var settleEnd = CreateLabel();
            AddInstruction(new NopInstuction(location).WithLabel(settleBegin));
            AddInstruction(new FunctionCallInstruction(location, settledSymbol, [], settledVar));
            AddInstruction(new GotoInstruction(location, settleEnd, settledVar, true));
            AddInstruction(new BinaryOperationInstruction(location, BinaryOperatorEnum.Add, spinVar, oneVar, spinVar));
            AddInstruction(new ReturnInstruction(location, null, ReturnStatus.Blocked));
            AddInstruction(new GotoInstruction(location, settleBegin));
            AddInstruction(new NopInstuction(location.EndLocation).WithLabel(settleEnd));

            EmitPortSlotReadRaw(ownerSymbol, portFieldSymbol, meta, to, location);
        }

        /// <summary>
        /// Immediate slot read (no settle): the channel's CURRENT value as
        /// the payload. Used by `wait change(port)` — edge detection
        /// re-samples the raw level every scheduler round (the
        /// `let v = x; while (x == v) { wait x; }` idiom it sugars), where
        /// settle-point granularity would miss single-round pulses.
        /// </summary>
        private void EmitPortSlotReadRaw(ISymbol ownerSymbol, ISymbol portFieldSymbol, PortMeta meta, ISymbol to, SourceLocation location)
        {
            // 2. raw channel object
            var payloadAuto = meta.PayloadType.WithMutability(Mutability.Auto);
            var chTmp = AllocTempSymbol(portFieldSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, portFieldSymbol, ownerSymbol, chTmp, false));
            // 2. ISource<T> view + current()
            var sourceType = Model.ResolveType($"__builtin.ISource<{payloadAuto.FullName()}>")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.ISource<{payloadAuto.FullName()}>", location, code: ErrorCode.E_RESOLVE_TYPE);
            var viewTmp = AllocTempSymbol(sourceType.WithMutability(Mutability.Mutable), location);
            AddCastExpression(new(chTmp), viewTmp, location);
            var currentSymbol = Model.ResolveSymbol($"__builtin.ISource<{payloadAuto.FullName()}>.current", i => i.IsFunction)
                ?? throw new BabyPenguinException($"Cant resolve __builtin.ISource<{payloadAuto.FullName()}>.current", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var currentRef = AllocTempSymbol(currentSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, currentSymbol, viewTmp, currentRef, true));
            var optionType = Model.ResolveType($"__builtin.Option<{payloadAuto.FullName()}>")
                ?? throw new BabyPenguinException($"Cant resolve __builtin.Option<{payloadAuto.FullName()}>", location, code: ErrorCode.E_RESOLVE_TYPE);
            var optTmp = AllocTempSymbol(optionType.WithMutability(Mutability.Mutable), location);
            AddInstruction(new FunctionCallInstruction(location, currentRef, [], optTmp));
            // 3. none -> clear runtime error; some -> payload into `to`
            var isSomeSymbol = Model.ResolveSymbol($"__builtin.Option<{payloadAuto.FullName()}>.is_some", i => i.IsFunction)
                ?? throw new BabyPenguinException($"Cant resolve __builtin.Option<{payloadAuto.FullName()}>.is_some", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            var isSomeRef = AllocTempSymbol(isSomeSymbol.TypeInfo, location);
            AddInstruction(new ReadMemberInstruction(location, isSomeSymbol, optTmp, isSomeRef, true));
            var chkTmp = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), location);
            AddInstruction(new FunctionCallInstruction(location, isSomeRef, [], chkTmp));
            var okLabel = CreateLabel();
            AddInstruction(new GotoInstruction(location, okLabel, chkTmp, true));
            var stringType = Model.BasicTypeNodes.String.ToType(Mutability.Immutable);
            var msgTmp = AllocTempSymbol(stringType, location);
            AddInstruction(new AssignLiteralToSymbolInstruction(location, msgTmp, stringType, "\"port read before any value was delivered\""));
            var i64Type = Model.BasicTypeNodes.I64.ToType(Mutability.Immutable);
            var codeTmp = AllocTempSymbol(i64Type, location);
            AddInstruction(new AssignLiteralToSymbolInstruction(location, codeTmp, i64Type, "100"));
            var throwSymbol = Model.ResolveSymbol("__builtin.__throw_runtime_error")
                ?? throw new BabyPenguinException("Cant resolve __builtin.__throw_runtime_error", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            AddInstruction(new FunctionCallInstruction(location, throwSymbol, [msgTmp, codeTmp], null));
            AddInstruction(new NopInstuction(location).WithLabel(okLabel));
            AddInstruction(new ReadEnumInstruction(location, optTmp, to));
        }

        // P1 try-bind: `if (let x := opt.some) { ... }` desugars to
        //   chk = <enum variant check>
        //   if (!chk) goto else;  x = payload(opt.some); <then-block>; goto endif; else: <else-block>; endif:
        // `x` is registered with the then-block's scope id → visible only in the then-branch.
        // Bind type for a try-bind: enum payload type for `let x := opt.some`,
        // or the annotation type for the cast form `let a : TO := b`.
        private IType TryBindBindType(TryBindExpression tb)
        {
            if (tb.TypeSpecifier != null)
            {
                return Model.ResolveType(tb.TypeSpecifier!.Name, scope: this)
                    ?? throw new BabyPenguinException($"Cant resolve try-bind type '{tb.TypeSpecifier.Name}'", tb.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
            }
            return ResolveExpressionType(tb.RHS!);
        }

        // Detects whether the RHS is an enum variant member access (the enum
        // form) without emitting any code. Returns the enum symbol if so.
        private bool TryResolveEnumVariant(MemberAccessExpression ma, out EnumSymbol enumSym)
        {
            enumSym = null!;
            try
            {
                var ownerType = ResolveExpressionType(ma.BaseExpression!);
                var enumTypeName = ownerType.TypeNode.FullName();
                var member = Model.ResolveSymbol(enumTypeName + "." + ma.Member!.Name, s => s.IsEnum, scope: this);
                var sym = (member is MutableSymbolProxy p ? p.Symbol : member) as EnumSymbol;
                if (sym == null) return false;
                enumSym = sym;
                return true;
            }
            catch { return false; }
        }

        // Emit the enum-variant check for `let x := opt.some` and a guarded write
        // of the payload into `aVar` (mirrors the `is` lowering).
        private void EmitTryBindEnumInto(TryBindExpression tb, MemberAccessExpression ma, EnumSymbol enumSym, ISymbol aVar, out ISymbol chkVar)
        {
            var loc = tb.SourceLocation;
            var enumVar = AddExpression(ma.BaseExpression!, false);
            var enumTypeName = enumVar.TypeInfo.TypeNode.FullName();
            var tempRight = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), loc);
            var tempLeft = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), loc);
            var enumValueSymbol = Model.ResolveSymbol(enumTypeName + "._value");
            if (enumValueSymbol == null)
                throw new BabyPenguinException($"Cant resolve symbol '{enumTypeName}._value'", loc, code: ErrorCode.E_RESOLVE_SYMBOL);
            AddInstruction(new ReadMemberInstruction(loc, enumValueSymbol, enumVar, tempLeft, false));
            AddInstruction(new AssignLiteralToSymbolInstruction(loc, tempRight, Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), enumSym.Value.ToString()));
            chkVar = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), loc);
            AddInstruction(new BinaryOperationInstruction(loc, BinaryOperatorEnum.Equal, tempLeft, tempRight, chkVar));
            var skip = CreateLabel();
            AddInstruction(new GotoInstruction(loc, skip, chkVar, false));
            AddExpression(ma, true, aVar);
            AddInstruction(new NopInstuction(loc).WithLabel(skip));
        }

        // Emit the cast-form check + binding: `let a : TO := b` — whether
        // `cast<TO>(b)` is valid. Folded to a bool constant when the static types
        // decide it; otherwise a runtime TypeCheck + guarded cast.
        private void EmitTryBindCastInto(TryBindExpression tb, ISymbol aVar, out ISymbol chkVar)
        {
            var loc = tb.SourceLocation;
            var rhsVar = AddExpression(tb.RHS!, false);
            var annType = Model.ResolveType(tb.TypeSpecifier!.Name, scope: this)
                ?? throw new BabyPenguinException($"Cant resolve type '{tb.TypeSpecifier.Name}'", tb.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
            chkVar = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), loc);
            var fold = ResolveCastFold(rhsVar.TypeInfo, annType, loc);
            if (fold == true)
            {
                AddInstruction(new AssignLiteralToSymbolInstruction(loc, chkVar, Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), "true"));
                AddCastExpression(new(rhsVar), aVar, loc);
            }
            else if (fold == false)
            {
                AddInstruction(new AssignLiteralToSymbolInstruction(loc, chkVar, Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), "false"));
                // dead branch — skip the cast (AddCastExpression would reject an
                // invalid cast); the then-branch never runs.
            }
            else
            {
                AddInstruction(new TypeCheckInstruction(loc, rhsVar, annType, chkVar));
                var skip = CreateLabel();
                AddInstruction(new GotoInstruction(loc, skip, chkVar, false));
                AddCastExpression(new(rhsVar), aVar, loc);
                AddInstruction(new NopInstuction(loc).WithLabel(skip));
            }
        }

        // Compile-time fold decision for `let a : TO := b`: true / false / null
        // (= runtime ISINSTANCE). Mirrors EmperorPenguin's analyze_try_bind.
        private bool? ResolveCastFold(IType rhs, IType ann, SourceLocation loc)
        {
            if (rhs.TypeNode.FullName() == ann.TypeNode.FullName()) return true;
            bool rhsPrim = rhs.TypeNode is BasicTypeNode;
            bool annPrim = ann.TypeNode is BasicTypeNode;
            if (rhsPrim && annPrim) return rhs.CanImplicitlyCastToWithoutMutability(ann);
            if (ann.IsInterfaceType)
            {
                if (rhsPrim)
                    throw new BabyPenguinException($"try-bind: cannot cast primitive '{rhs.FullName()}' to interface '{ann.FullName()}'", loc, code: ErrorCode.E_TYPE_MISMATCH);
                if (rhs.IsClassType || rhs.IsEnumType) return rhs.CanImplicitlyCastToWithoutMutability(ann);
                return null; // interface/generic rhs → runtime
            }
            if (ann.IsClassType)
            {
                if (rhs.IsClassType) return rhs.CanImplicitlyCastToWithoutMutability(ann);
                if (rhs.IsInterfaceType) return null; // runtime
                throw new BabyPenguinException($"try-bind: cannot cast '{rhs.FullName()}' to class '{ann.FullName()}'", loc, code: ErrorCode.E_TYPE_MISMATCH);
            }
            return null;
        }

        // Emit the bool check + (guarded) binding write for a try-bind, dispatching
        // to the enum-variant or cast form.
        private void EmitTryBind(TryBindExpression tb, ISymbol aVar, out ISymbol chkVar)
        {
            if (tb.RHS is MemberAccessExpression ma && TryResolveEnumVariant(ma, out var enumSym))
            {
                EmitTryBindEnumInto(tb, ma, enumSym, aVar, out chkVar);
                return;
            }
            if (tb.TypeSpecifier != null)
            {
                EmitTryBindCastInto(tb, aVar, out chkVar);
                return;
            }
            throw new BabyPenguinException("try-bind RHS is not a supported matchable (add a ': TO' type annotation for cast checks)", tb.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
        }

        private void CompileTryBindIf(IfStatement ifStatement, TryBindExpression tb)
        {
            var thenBlock = GetTryBindBlock(ifStatement.MainStatement, ifStatement.SourceLocation);
            var loc = tb.SourceLocation;
            var bt = TryBindBindType(tb);
            var aVar = AddVariableSymbol(tb.VariableName!.Name, true, new Or<string, IType>(bt), loc, null, false, null, Mutability.Unspecified, thenBlock.BlockScopeId);
            EmitTryBind(tb, aVar, out var chkVar);

            var elseLabel = CreateLabel();
            var endifLabel = CreateLabel();
            AddInstruction(new GotoInstruction(loc, elseLabel, chkVar, false));
            AddStatement(ifStatement.MainStatement!);
            AddInstruction(new GotoInstruction(loc, endifLabel));
            AddInstruction(new NopInstuction(ifStatement.SourceLocation.EndLocation).WithLabel(elseLabel));
            if (ifStatement.HasElse) AddStatement(ifStatement.ElseStatement!);
            AddInstruction(new NopInstuction(ifStatement.SourceLocation.EndLocation).WithLabel(endifLabel));
        }

        // P1 try-bind while: `while (let x := opt.some) { ... }` re-binds x each iteration.
        private void CompileTryBindWhile(WhileStatement whileStatement, TryBindExpression tb)
        {
            var bodyBlock = GetTryBindBlock(whileStatement.BodyStatement, whileStatement.SourceLocation);
            var loc = tb.SourceLocation;
            var aVar = AddVariableSymbol(tb.VariableName!.Name, true, new Or<string, IType>(TryBindBindType(tb)), loc, null, false, null, Mutability.Unspecified, bodyBlock.BlockScopeId);
            var beginLabel = CreateLabel();
            var endLabel = CreateLabel();
            AddInstruction(new NopInstuction(loc).WithLabel(beginLabel));
            CodeContainerData.CurrentWhileLoop.Push(new CurrentWhileLoopInfo(beginLabel, endLabel));
            EmitTryBind(tb, aVar, out var chkVar);
            AddInstruction(new GotoInstruction(loc, endLabel, chkVar, false));
            AddStatement(whileStatement.BodyStatement!);
            AddInstruction(new GotoInstruction(loc, beginLabel));
            CodeContainerData.CurrentWhileLoop.Pop();
            AddInstruction(new NopInstuction(whileStatement.SourceLocation.EndLocation).WithLabel(endLabel));
        }

        private static CodeBlockExpression GetTryBindBlock(Statement stmt, SourceLocation loc)
        {
            if (stmt is { StatementType: Statement.Type.SubBlock, CodeBlockExpression: { } block })
                return block;
            throw new BabyPenguinException("try-bind if/while body must be a brace block in this version", loc, code: ErrorCode.E_TYPE_MISMATCH);
        }

        // P2 general try-bind: `let a := b` used as a boolean VALUE (not a whole
        // if/while condition). Registers `a` in the enclosing scope and emits the
        // check + guarded binding write.
        private void AddGeneralTryBind(TryBindExpression tb, ISymbol? to, bool isVariableInitialize)
        {
            var loc = tb.SourceLocation;
            // The variable was registered during ResolveExpressionType (or pass 03
            // for the cast form) so the enclosing `&&` chain's later operands can
            // resolve it; reuse it here.
            var aVar = Model.ResolveShortSymbol(tb.VariableName!.Name, scope: this, requireSymbolTypeInferred: false, expressionScopeId: tb.ScopeId, referenceLocation: tb.SourceLocation)
                ?? AddVariableSymbol(tb.VariableName!.Name, true, new Or<string, IType>(TryBindBindType(tb)), loc, null, false, null, Mutability.Unspecified, tb.ScopeId);
            EmitTryBind(tb, aVar, out var chkVar);
            if (to != null)
                AddAssignmentExpression(new(chkVar), to, isVariableInitialize, null, loc);
        }

        public IType ResolveBinaryOperationType(BinaryOperatorEnum op, IEnumerable<IType> opType, SourceLocation sourceLocation)
        {
            var types = opType.ToList();
            if (types.Count == 0)
            {
                throw new NotImplementedException();
            }
            IType checkTypes(List<IType> types, bool allowImplicitConversion = true)
            {
                if (types.Find(i => i.IsClassType) != null)
                {
                    throw new BabyPenguinException($"Type {types.Find(i => i.IsClassType)} can't be used here", sourceLocation, code: ErrorCode.E_INTERNAL);
                }

                if (!allowImplicitConversion)
                {
                    foreach (var t in types.Skip(1))
                        if (t.FullName() != types.First().FullName())
                            throw new BabyPenguinException($"Incompatible types in expression, expected '{types.First()}' but got '{t}'", sourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                }
                else
                {
                    return types.Aggregate((a, b) =>
                    {
                        if (a.CanImplicitlyCastTo(b))
                            return b;
                        else if (b.CanImplicitlyCastTo(a))
                            return a;
                        else
                            throw new BabyPenguinException($"Incompatible types in expression, expected '{a}' but got '{b}'", sourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                    });
                }
                return types.First();
            }

            switch (op)
            {
                case BinaryOperatorEnum.Add:
                case BinaryOperatorEnum.Subtract:
                case BinaryOperatorEnum.Multiply:
                case BinaryOperatorEnum.Divide:
                case BinaryOperatorEnum.Modulo:
                case BinaryOperatorEnum.BitwiseAnd:
                case BinaryOperatorEnum.BitwiseOr:
                case BinaryOperatorEnum.BitwiseXor:
                    if (types.Count > 1)
                        return checkTypes(types, true);
                    else
                        return types.First();
                case BinaryOperatorEnum.LessThan:
                case BinaryOperatorEnum.GreaterThan:
                case BinaryOperatorEnum.LessThanOrEqual:
                case BinaryOperatorEnum.GreaterThanOrEqual:
                case BinaryOperatorEnum.Equal:
                case BinaryOperatorEnum.NotEqual:
                    if (types.Count > 1)
                    {
                        checkTypes(types, true);
                        return Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                    }
                    else
                        return types.First();
                case BinaryOperatorEnum.Is:
                    if (types.Count > 1)
                    {
                        return Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                    }
                    else return types.First();
                case BinaryOperatorEnum.LogicalAnd:
                case BinaryOperatorEnum.LogicalOr:
                    if (types.Count > 1)
                    {
                        checkTypes(types, true);
                        if (types.All(t => t.IsBoolType))
                        {
                            return Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                        }
                        else
                        {
                            throw new BabyPenguinException($"Logical operators can only be used with bool types, but got '{types.First()}'", sourceLocation, code: ErrorCode.E_COND_NOT_BOOL);
                        }
                    }
                    else
                        return types.First();
            }
            throw new NotImplementedException();
        }

        public void ResolveMemberAccessExpressionSymbol(MemberAccessExpression expression, out IType? ownerType, out ISymbol targetSymbol)
        {
            // global static variable
            if (Model.ResolveSymbol(expression.Text, s => s.IsStatic, scope: this) is ISymbol symbol)
            {
                targetSymbol = symbol;
                ownerType = null;
                return;
            }

            // Resolve base expression type. A port member base keeps its
            // CHANNEL type here (symbolic resolution: this.y.write resolves
            // write on IChannel) — the bare-read payload conversion only
            // applies to value reads, never to member resolution.
            IType baseType;
            if (expression.BaseExpression!.GetEffectiveExpression() is MemberAccessExpression basePortMa
                && IsPortMemberAccess(basePortMa, out _, out var basePortField, out _))
                baseType = basePortField.TypeInfo;
            else
                baseType = ResolveExpressionType(expression.BaseExpression!);

            // If base is a type reference, resolve as static/type member
            if (baseType is TypeReferenceType typeReference)
            {
                var type = typeReference.TypeReference;
                var memberName = expression.Member!.Name;

                // Try to find a function on the type. Resolve against the TYPE
                // NODE (the symbol container) — `type` itself is an IType
                // wrapper and does not implement ISemanticScope.
                var funcSymbol = Model.ResolveShortSymbol(memberName, s => s.IsFunction, scope: type.TypeNode as ISemanticScope);
                if (funcSymbol != null)
                {
                    // An INTERFACE method has no single implementation — an
                    // unbound reference to it cannot resolve to one function.
                    if (funcSymbol.Parent is ITypeNode { Type: TypeEnum.Interface })
                        throw new BabyPenguinException($"'{expression.Text}' is an interface method and has no single implementation — reference it through a concrete class", expression.SourceLocation, code: ErrorCode.E_CALL_NOT_FUNCTION);
                    ownerType = null;
                    targetSymbol = funcSymbol;
                    return;
                }

                // Try to find static interface function for classes implementing interfaces
                if (type.TypeNode is IVTableContainer vtableContainer)
                {
                    var candidates = vtableContainer.VTables
                        .Select(vtable => vtable.Slots.Find(s =>
                            s.InterfaceSymbol.IsFunction &&
                            s.InterfaceSymbol.Name == memberName))
                        .Where(slot => slot != null)
                        .ToList();

                    if (candidates.Count > 1)
                    {
                        var candidateNames = candidates.Select(c => c!.InterfaceSymbol.FullName());
                        throw new BabyPenguinException($"Ambiguous static interface function '{memberName}' between: {string.Join(" & ", candidateNames)}", expression.SourceLocation, code: ErrorCode.E_INTERNAL);
                    }
                    else if (candidates.Count == 1)
                    {
                        ownerType = null;
                        targetSymbol = candidates[0]!.ImplementationSymbol;
                        return;
                    }
                }

                throw new BabyPenguinException($"Since '{type}' is a type, '{expression.Text}' is expected to be a function'", code: ErrorCode.E_CALL_NOT_FUNCTION);
            }

            // Instance member access
            ownerType = baseType;
            var member = Model.ResolveSymbol(ownerType.FullName() + "." + expression.Member!.Name);

            if (member == null && ownerType.TypeNode is IVTableContainer cls)
            {
                // try implicit conversion to interface
                var candidates = cls.ImplementedInterfaces.Select(
                    intf => Model.ResolveShortSymbol(expression.Member.Name, scope: intf)
                ).Where(s => s != null).ToList();
                if (candidates.Count > 1)
                    throw new BabyPenguinException($"Ambiguous interface method for {expression.Member.Name}, please explicitly specify cast to interface", expression.SourceLocation, code: ErrorCode.E_INTERNAL);
                else if (candidates.Count == 1)
                    member = candidates[0];
            }

            if (member == null)
                throw new BabyPenguinException($"Cant resolve symbol '{expression.Member.Name}'", expression.Member.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);

            targetSymbol = member;
        }

        public IType ResolveExpressionType(ISyntaxExpression expression)
        {

            switch (expression)
            {
                case TryBindExpression tb:
                    // Register the pattern variable during type resolution so that
                    // later operands in the same `&&` chain (e.g. `x > 10`) can
                    // resolve it — ResolveExpressionType runs before codegen of
                    // the operands. AddGeneralTryBind reuses this registration.
                    if (Model.ResolveShortSymbol(tb.VariableName!.Name, scope: this, requireSymbolTypeInferred: false, expressionScopeId: tb.ScopeId, referenceLocation: tb.SourceLocation) == null)
                        AddVariableSymbol(tb.VariableName!.Name, true, new Or<string, IType>(TryBindBindType(tb)), tb.SourceLocation, null, false, null, Mutability.Unspecified, tb.ScopeId);
                    return Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                case MatchExpression m:
                    {
                        // A match is rewritten at binding time into an
                        // if/try-bind/is/== chain (memoized on the node —
                        // AddExpression reuses the same subtree); its type is
                        // the chain's type. See MatchRewriter.
                        var rewritten = MatchRewriter.EnsureRewritten(m, this);
                        return ResolveExpressionType(rewritten);
                    }
                case Expression exp:
                    return ResolveExpressionType(exp.SubExpression!);
                case LogicalOrExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.LogicalOr, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case LogicalAndExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.LogicalAnd, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case BitWiseOrExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.BitwiseOr, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case BitwiseXorExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.BitwiseXor, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case BitwiseAndExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.BitwiseAnd, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case EqualityExpression exp:
                    if (exp.Operator == BinaryOperatorEnum.Is)
                        // return ResolveBinaryOperationType(BinaryOperatorEnum.Is, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                        return exp.SubExpressions.Count == 1 ? ResolveExpressionType(exp.SubExpressions[0]) : Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                    else
                        return ResolveBinaryOperationType(BinaryOperatorEnum.Equal, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case RelationalExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.GreaterThan, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case AdditiveExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.Add, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case MultiplicativeExpression exp:
                    return ResolveBinaryOperationType(BinaryOperatorEnum.Multiply, exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                case CastExpression exp:
                    {
                        var t = Model.ResolveType(exp.CastTypeSpecifier!.Name, scope: this);
                        if (t == null) throw new BabyPenguinException($"Cant resolve type '{exp.CastTypeSpecifier.Name}'", exp.CastTypeSpecifier.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                        else return t;
                    }
                case UnaryExpression exp:
                    if (exp.HasUnaryOperator)
                    {
                        switch (exp.UnaryOperator)
                        {
                            case UnaryOperatorEnum.Deref:
                            case UnaryOperatorEnum.Ref:
                                throw new NotImplementedException();
                            case UnaryOperatorEnum.Minus:
                                var type = ResolveExpressionType(exp.SubExpression!);
                                return type.Type switch
                                {
                                    TypeEnum.U8 => Model.BasicTypeNodes.I8.ToType(Mutability.Immutable),
                                    TypeEnum.U16 => Model.BasicTypeNodes.I16.ToType(Mutability.Immutable),
                                    TypeEnum.U32 => Model.BasicTypeNodes.I32.ToType(Mutability.Immutable),
                                    _ => type
                                };
                            case UnaryOperatorEnum.Plus:
                                {
                                    var opType = ResolveExpressionType(exp.SubExpression!);
                                    if (opType.IsStringType)
                                        throw new BabyPenguinException(
                                            "Cannot apply unary '+' to string type",
                                            exp.SubExpression!.SourceLocation,
                                            code: ErrorCode.E_TYPE_MISMATCH);
                                    return opType;
                                }
                            case UnaryOperatorEnum.BitwiseNot:
                                return ResolveExpressionType(exp.SubExpression!);
                            case UnaryOperatorEnum.LogicalNot:
                                return Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                        }
                    }
                    else
                    {
                        return ResolveExpressionType(exp.SubExpression!);
                    }
                    break;
                case PostfixExpression exp:
                    switch (exp.PostfixExpressionType)
                    {
                        case PostfixExpression.Type.FunctionCall:
                            return ResolveExpressionType(exp.SubFunctionCallExpression!);
                        case PostfixExpression.Type.MemberAccess:
                            return ResolveExpressionType(exp.SubMemberAccessExpression!);
                        // case PostfixExpression.Type.Slicing:
                        //     return ResolveExpressionType(exp.SubSlicingExpression!);
                        case PostfixExpression.Type.PrimaryExpression:
                            return ResolveExpressionType(exp.SubPrimaryExpression!);
                        case PostfixExpression.Type.New:
                            return ResolveExpressionType(exp.SubNewExpression!);
                        case PostfixExpression.Type.Wait:
                            return ResolveExpressionType(exp.SubWaitExpression!);
                        case PostfixExpression.Type.SpawnAsync:
                            return ResolveExpressionType(exp.SubSpawnAsyncExpression!);
                    }
                    break;
                case FunctionCallExpression exp:
                    {
                        if (TryGetArrayCallReturnType(exp) is IType arrayRet)
                            return arrayRet;
                        var funcType = ResolveExpressionType(exp.Callee!);
                        // A non-function callee is a user type error, not a
                        // compiler crash: `fun` types carry the return type as
                        // their first generic argument, so anything else has no
                        // `.First()` to read (see
                        // Tests/BasicTest/CallNonFunctionLocalCrash.md).
                        if (!funcType.IsFunctionType || funcType.GenericArguments.Count == 0)
                            throw new BabyPenguinException(
                                $"Called something not a function: '{exp.Callee!.BuildText()}' has type '{funcType}'",
                                exp.Callee.SourceLocation, code: ErrorCode.E_CALL_NOT_FUNCTION);
                        return funcType.GenericArguments.First();
                    }
                case MemberAccessExpression exp:
                    {
                        // Array magic member (a.at / a.set / a.size / a.iter /
                        // a.iter_mut): resolve through the specialized
                        // __builtin.__ArrayBuiltin<Elem> class before the
                        // generic member path (arrays declare no members).
                        if (exp.Member?.Name is "at" or "set" or "size" or "iter" or "iter_mut")
                        {
                            var arrayBaseType = TryResolveExpressionTypeQuiet(exp.BaseExpression!);
                            if (ArrayElementOf(arrayBaseType) is ArrayTypeNode arrayElem)
                            {
                                var arrayMethodSym = ResolveArrayBuiltinMethod(arrayElem.ElementText, exp.Member.Name, exp.SourceLocation, exp);
                                return arrayMethodSym.TypeInfo;
                            }
                        }

                        // First check if the full expression is a type reference (e.g., Namespace.NestedType)
                        var fullType = Model.ResolveType(exp.Text, scope: this);
                        if (fullType != null)
                            return new TypeReferenceType(fullType);

                        ResolveMemberAccessExpressionSymbol(exp, out var ownerType, out var symbol);
                        // Interface-cast immediate-call exception: for
                        // `cast<I>(prim).m(...)` the resolved ownerType is the
                        // cast TARGET (an interface), which can never satisfy
                        // the `this` check of an interface method below.
                        // Substitute the cast's INNER primitive as the owner
                        // so the check takes the primitive-impl path (exact
                        // match for annotated `this: T` signatures, the
                        // primitiveImplReceiver allowance otherwise). The IR
                        // emission side (AddMemberAccessExpression) performs
                        // the matching rewrite.
                        if (ownerType?.TypeNode is IInterfaceNode
                            && exp.BaseExpression?.GetEffectiveExpression() is CastExpression tcExpr
                            && tcExpr.SubExpression != null)
                        {
                            var tcInner = TryResolveExpressionTypeQuiet(tcExpr.SubExpression);
                            if (tcInner?.TypeNode is BasicTypeNode)
                                ownerType = tcInner;
                        }
                        if (symbol is FunctionSymbol fs && !fs.IsStatic)
                        {
                            // check this type
                            var thisType = symbol.TypeInfo.GenericArguments[1];
                            if (ownerType == null)
                            {
                                // Unbound method reference (`Temp.call` where call is an
                                // instance method): the value keeps the receiver as the
                                // first parameter — fun<Ret, Owner, Params...>. Calling it
                                // passes the receiver explicitly (a.b(x) ≡ Temp.b(a, x));
                                // the runtime's owner-less dispatch forwards arguments
                                // as-is, so this param reads the first explicit argument.
                                return (fs.IsAsync ? Model.BasicTypeNodes.AsyncFun : Model.BasicTypeNodes.Fun)
                                    .Specialize([.. symbol.TypeInfo.GenericArguments]).ToType(Mutability.Mutable);
                            }

                            if (ownerType.IsMutable == Mutability.Auto) ownerType = ownerType.WithMutability(Mutability.Immutable);

                            // Primitive interface-method dispatch: `impl IHash for i64`
                            // attaches the vtable to the i64 BasicTypeNode, and the
                            // member-resolution fallback returns the INTERFACE's
                            // declaration symbol, whose unannotated `this` binds to the
                            // interface type itself. A primitive receiver can never
                            // implicitly cast to that — accept any primitive owner here;
                            // the vtable's attach target (that exact primitive type)
                            // already guarantees the receiver matches the impl.
                            // Box interface forwarding: a forwarded method keeps the
                            // interface's declared `this` type (e.g. IStringOps's
                            // `this: string`), but the receiver is the Box — accept it
                            // when the Box's T IS the declared this type (the forwarded
                            // impl runs against this.value).
                            var boxForwardReceiver = ownerType.TypeNode is IClassNode boxCls
                                && boxCls.GenericType?.FullName() == "__builtin.Box<?>"
                                && ownerType.GenericArguments.Count == 1
                                && thisType.TypeNode is BasicTypeNode
                                && ownerType.GenericArguments[0].TypeNode?.FullName() == thisType.TypeNode.FullName();
                            var primitiveImplReceiver = (ownerType.TypeNode is BasicTypeNode && thisType.TypeNode is IInterfaceNode) || boxForwardReceiver;
                            if (!primitiveImplReceiver && !ownerType.CanImplicitlyCastTo(thisType))
                                throw new BabyPenguinException($"Cant use {ownerType} as 'this' param of type {thisType} for function {fs.FullName()}", exp.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);

                            // pack fat pointer, remove first argument
                            return (fs.IsAsync ? Model.BasicTypeNodes.AsyncFun : Model.BasicTypeNodes.Fun).Specialize([.. symbol.TypeInfo.GenericArguments.Take(1), .. symbol.TypeInfo.GenericArguments.Skip(2)]).ToType(Mutability.Mutable);
                        }
                        else
                        {
                            // A bare port read yields the PAYLOAD (the channel's
                            // current slot): `f.y + 1`, `let v = f.y` work on T.
                            // Method accesses (this.y.write) keep the function
                            // path above; `wait port` reads the channel raw.
                            if (ownerType != null && !symbol.IsFunction
                                && PortRegistry.Find(ownerType.WithMutability(Mutability.Auto).FullName(), symbol.Name) is PortMeta portMeta)
                                return portMeta.PayloadType.WithMutability(Mutability.Auto);

                            // A member read follows its base view: MutableSymbolProxy already
                            // computed the member's mutability from the base's view, but its
                            // TypeInfo is still the member's declared type. An Auto member read
                            // through a MUTABLE base (a class field, an enum payload with no
                            // mutability marker) is lifted to a mutable view here, so the next
                            // link of a derived chain (h.mid.leaf.inc(), e.some.inc()) sees the
                            // right receiver.
                            // Lifting only: the immutable side keeps returning the declared type
                            // as is (Auto is not folded to !mut — several places compare types by
                            // FullName()). A field sitting in a generic-argument position
                            // (Box<!mut X>.value) has its view type written out and does not follow.
                            if (symbol is MutableSymbolProxy { IsMutable: Mutability.Mutable } view
                                && view.Symbol.IsMutable == Mutability.Auto
                                && view.TypeInfo.IsMutable == Mutability.Auto)
                                return view.TypeInfo.WithMutability(Mutability.Mutable);
                            return symbol.TypeInfo;
                        }
                    }
                case PrimaryExpression exp:
                    switch (exp.PrimaryExpressionType)
                    {
                        case PrimaryExpression.Type.Identifier:
                            var symbol = Model.ResolveShortSymbol(exp.Identifier!.Name,
                                s => !s.IsClassMember, scope: this, requireSymbolTypeInferred: false, expressionScopeId: exp.ScopeId, excludeSymbols: InitializingExcludes, referenceLocation: exp.SourceLocation);
                            if (symbol != null)
                            {
                                if (symbol.TypeInferStatus != TypeInferStatus.ExplicitTyped)
                                    InferVariableType(symbol);
                                return symbol.TypeInfo;
                            }
                            else
                            {
                                var type = Model.ResolveType(exp.Identifier.Name, scope: this);
                                if (type != null) return new TypeReferenceType(type);
                            }
                            throw new BabyPenguinException($"Cant resolve symbol '{exp.Identifier!.Name}'", exp.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                        case PrimaryExpression.Type.Constant:
                            var t = Model.BasicTypeNodes.ResolveLiteralType(exp.Literal!);
                            if (t == null)
                                throw new BabyPenguinException($"Cant resolve literal type '{exp.Literal}'", exp.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                            else
                                return t;
                        case PrimaryExpression.Type.StringLiteral:
                            return Model.BasicTypeNodes.String.ToType(Mutability.Immutable);
                        case PrimaryExpression.Type.BoolLiteral:
                            return Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable);
                        case PrimaryExpression.Type.VoidLiteral:
                            return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                        case PrimaryExpression.Type.ParenthesizedExpression:
                            return ResolveExpressionType(exp.ParenthesizedExpression!);
                        case PrimaryExpression.Type.LambdaFunction:
                            return ResolveExpressionType(exp.LambdaFunction!);
                        case PrimaryExpression.Type.CodeBlockExpression:
                            return ResolveExpressionType(exp.CodeBlockExpression!);
                        case PrimaryExpression.Type.IfExpression:
                            return ResolveExpressionType(exp.IfExpression!);
                        case PrimaryExpression.Type.WhileExpression:
                            return ResolveExpressionType(exp.WhileExpression!);
                        case PrimaryExpression.Type.Cast:
                            return ResolveExpressionType(exp.CastExpression!);
                        case PrimaryExpression.Type.MatchExpression:
                            return ResolveExpressionType(exp.MatchExpression!);
                    }
                    break;
                case NewExpression exp:
                    {
                        var res = Model.ResolveType(exp.TypeSpecifier!.Name, scope: this);
                        if (res == null)
                        {
                            // if new enum, remove last dot and try again
                            var parts = NameComponents.SplitStringPreservingAngleBrackets(exp.TypeSpecifier.Name, '.');
                            if (parts.Count > 1)
                            {
                                var typeStr = parts.Take(parts.Count - 1).Aggregate((a, b) => a + "." + b);
                                res = Model.ResolveType(typeStr, scope: this);
                            }
                        }

                        if (res == null)
                            throw new BabyPenguinException($"Cant resolve type '{exp.TypeSpecifier.Name}'", exp.TypeSpecifier.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                        return res.WithMutability(Mutability.Mutable);
                    }
                case WaitExpression exp:
                    {
                        if (exp.Expression == null)
                        {
                            return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                        }
                        else if (exp.IsChangeUnit)
                        {
                            // `wait change(x)` yields the watched expression's
                            // NEW value once it differs from the entry sample.
                            return ResolveExpressionType(exp.ChangeWatchedExpression);
                        }
                        else
                        {
                            var waitExpType = ResolveExpressionType(exp.Expression);
                            var mutability = waitExpType.IsMutable;
                            var waitExpTypeNode = waitExpType.TypeNode;
                            if (waitExpTypeNode!.FullName() == "void") return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);

                            if (waitExpType.IsFutureType)
                            {
                                var futureType = waitExpTypeNode.GetImplementedInterfaceType("__builtin.IFuture<?>", exp.Expression.SourceLocation) ?? throw new BabyPenguinException($"Type '{waitExpType.FullName()}' does not implement __builtin.IFuture<?> interface", exp.SourceLocation, code: ErrorCode.E_ASYNC_INVALID);

                                return futureType.GenericArguments.FirstOrDefault() ?? Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                            }
                            else
                            {
                                return waitExpType;
                            }
                        }
                    }
                case SpawnAsyncExpression exp:
                    {
                        return ResolveSpawnAsyncExpressionType(exp);
                    }
                case LambdaFunctionExpression exp:
                    {
                        var returnType = Model.ResolveType(exp.ReturnType!.Name, scope: this) ?? throw new BabyPenguinException($"Cant resolve type '{exp.ReturnType.Name}'", exp.ReturnType.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                        var parameters = exp.Parameters.Select(p => Model.ResolveType(p.Text, scope: this) ?? throw new BabyPenguinException($"Cant resolve type '{p.Text}'", p.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE)).ToList();
                        var funType = (exp.IsAsync ? Model.BasicTypeNodes.AsyncFun : Model.BasicTypeNodes.Fun).Specialize([returnType, .. parameters]).ToType(Mutability.Mutable);
                        return funType;
                    }
                case CodeBlockExpression exp:
                    {
                        if (exp.TrailingExpression != null)
                            return ResolveExpressionType(exp.TrailingExpression);
                        // Check if last item is an if-statement with code block branches —
                        // the grammar may parse an if-expression as ifStatement in code blocks
                        if (exp.BlockItems.Count > 0)
                        {
                            var last = exp.BlockItems[^1];
                            if (last.Type == CodeBlockItem.CodeBlockItemType.Statement
                                && last.Statement?.StatementType == Statement.Type.IfStatement)
                            {
                                return ResolveIfStatementType(last.Statement.IfStatement!);
                            }
                        }
                        return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                    }
                case IfExpression exp:
                    {
                        if (exp.HasElse)
                        {
                            // If main branch's trailing expression is null, check if the last block item
                            // is an if-statement that should be treated as an if-expression (grammar ambiguity)
                            if (exp.MainBranch?.TrailingExpression == null)
                            {
                                if (exp.MainBranch != null && exp.MainBranch.BlockItems.Count > 0)
                                {
                                    var last = exp.MainBranch.BlockItems[^1];
                                    if (last.Type == CodeBlockItem.CodeBlockItemType.Statement
                                        && last.Statement?.StatementType == Statement.Type.IfStatement)
                                    {
                                        var ifMainType = ResolveIfStatementType(last.Statement.IfStatement!);
                                        // Check else branch type too
                                        if (exp.ElseBranch != null)
                                        {
                                            if (exp.ElseBranch.TrailingExpression == null)
                                                return ifMainType;
                                            var elseType = ResolveExpressionType(exp.ElseBranch.TrailingExpression);
                                            if (ifMainType.FullName() != elseType.FullName())
                                            {
                                                if (ifMainType.TypeNode?.FullName() == elseType.TypeNode?.FullName())
                                                    return ifMainType;
                                                throw new BabyPenguinException($"If expression branches have different types: '{ifMainType}' and '{elseType}'", exp.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                                            }
                                        }
                                        return ifMainType;
                                    }
                                }
                                return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                            }
                            var mainType = ResolveExpressionType(exp.MainBranch.TrailingExpression);
                            if (exp.ElseBranch != null)
                            {
                                if (exp.ElseBranch.TrailingExpression == null)
                                    return mainType;
                                var elseType = ResolveExpressionType(exp.ElseBranch.TrailingExpression);
                                if (mainType.FullName() != elseType.FullName())
                                {
                                    // Allow when the underlying type matches (mutability may differ)
                                    if (mainType.TypeNode?.FullName() == elseType.TypeNode?.FullName())
                                        return mainType;
                                    throw new BabyPenguinException($"If expression branches have different types: '{mainType}' and '{elseType}'", exp.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                                }
                            }
                            return mainType;
                        }
                        else
                        {
                            return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                        }
                    }
                case WhileExpression exp:
                    {
                        // While expression type is determined by break expressions in the body
                        var breakType = InferWhileExpressionType(exp.Body!);
                        return breakType ?? Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                    }
                default:
                    break;
            }
            throw new BabyPenguinException($"Unsupported expression type '{expression.GetType()}'", expression.SourceLocation, code: ErrorCode.E_UNSUPPORTED);
        }

        /// <summary>
        /// Resolve the type of an if-statement that was parsed as a statement (due to grammar ambiguity)
        /// but is intended as a value-returning if-expression. Both branches must be code blocks.
        /// </summary>
        IType ResolveIfStatementType(BabyPenguin.Parser.SyntaxNodes.IfStatement ifStmt)
        {
            // Main branch type
            var mainType = Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
            if (ifStmt.MainStatement?.StatementType == Statement.Type.SubBlock
                && ifStmt.MainStatement.CodeBlockExpression?.TrailingExpression != null)
            {
                mainType = ResolveExpressionType(ifStmt.MainStatement.CodeBlockExpression.TrailingExpression);
            }

            // Else branch type (if present)
            if (ifStmt.HasElse && ifStmt.ElseStatement != null)
            {
                IType elseType;
                if (ifStmt.ElseStatement.StatementType == Statement.Type.SubBlock
                    && ifStmt.ElseStatement.CodeBlockExpression?.TrailingExpression != null)
                {
                    elseType = ResolveExpressionType(ifStmt.ElseStatement.CodeBlockExpression.TrailingExpression);
                }
                else if (ifStmt.ElseStatement.StatementType == Statement.Type.IfStatement)
                {
                    // else-if: recursively resolve
                    elseType = ResolveIfStatementType(ifStmt.ElseStatement.IfStatement!);
                }
                else
                {
                    return mainType;
                }

                // Check type compatibility
                if (mainType.FullName() != elseType.FullName())
                {
                    if (mainType.TypeNode?.FullName() == elseType.TypeNode?.FullName())
                        return mainType;
                    throw new BabyPenguinException($"If expression branches have different types: '{mainType}' and '{elseType}'", ifStmt.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                }
            }

            return mainType;
        }

        IType? InferWhileExpressionType(ISyntaxNode node)
        {
            if (node is JumpStatement js && js.JumpType == JumpStatement.Type.Break && js.BreakExpression != null)
                return ResolveExpressionType(js.BreakExpression);

            foreach (var child in node.Children)
            {
                var type = InferWhileExpressionType(child.Value);
                if (type != null) return type;
            }
            return null;
        }

        IType ResolveSpawnAsyncExpressionType(SpawnAsyncExpression exp)
        {
            // TODO: change to lambda expression
            if (exp.Expression == null) throw new BabyPenguinException($"async expression must not be empty.", null, code: ErrorCode.E_ASYNC_INVALID);
            var funcReturnType = ResolveExpressionType(exp.Expression);
            IType futureType = funcReturnType;

            // generator?
            if (funcReturnType.TypeNode?.GenericType?.FullName() == "__builtin.IGenerator<?>" && funcReturnType.GenericArguments.FirstOrDefault() is IType argType)
                futureType = argType;

            // A spawn expression CREATES a fresh future owned by the caller, so
            // the expression's view is mutable (EmperorPenguin types `async f()`
            // the same way). Without this, `let f : mut IFuture<T> = async f();`
            // — the natural spelling — would be an immutable value in a mutable
            // slot and the store rule would reject it.
            return Model.ResolveType($"__builtin.IFuture<{futureType!.FullName()}>")!.WithMutability(Mutability.Mutable);
        }


        public bool CheckMemberAccessExpressionIsStatic(MemberAccessExpression exp)
        {
            // Check if base resolves to a type (static access)
            var baseType = ResolveExpressionType(exp.BaseExpression!);
            if (baseType is TypeReferenceType)
                return true;

            // Check if base is a simple local variable (instance access)
            if (exp.BaseExpression is PrimaryExpression primaryExp && primaryExp.PrimaryExpressionType == PrimaryExpression.Type.Identifier)
            {
                var symbol = Model.ResolveShortSymbol(primaryExp.Identifier!.Name,
                    s => !s.IsClassMember, scope: this, expressionScopeId: exp.ScopeId, referenceLocation: primaryExp.SourceLocation);
                if (symbol != null)
                    return false;
            }

            // Check if full text resolves to a static symbol
            var staticSymbol = Model.ResolveSymbol(exp.Text, s => s.IsStatic || s.IsEnum, scope: this);
            if (staticSymbol != null)
                return true;

            var nonStaticSymbol = Model.ResolveSymbol(exp.Text, s => !s.IsStatic, scope: this);
            if (nonStaticSymbol != null)
                return false;

            throw new BabyPenguinException($"Cant determine expression type for '{exp.Text}'", exp.SourceLocation, code: ErrorCode.E_INTERNAL);
        }

        public ISymbol SchedulerAddSimpleJob(ISymbol functionSymbol, SourceLocation sourceLocation, ISymbol targetSymbol)
        {
            if (targetSymbol.TypeNode?.GenericType?.IsFutureType == true)
                throw new BabyPenguinException($"expecting symbol '{targetSymbol.FullName()}' to be of type '__builtin.IFuture<?>'", sourceLocation, code: ErrorCode.E_ASYNC_INVALID);
            var futureResultType = targetSymbol.TypeInfo.GenericArguments.FirstOrDefault();
            if (futureResultType == null)
                throw new BabyPenguinException($"can't get generic argument of symbol '{targetSymbol.FullName()}'", sourceLocation, code: ErrorCode.E_INTERNAL);
            if (functionSymbol is not FunctionSymbol && functionSymbol is not FunctionVariableSymbol)
                throw new BabyPenguinException($"expecting symbol '{functionSymbol.FullName()}' to be a function symbol", sourceLocation, code: ErrorCode.E_INTERNAL);

            var DefaultRoutineType = Model.ResolveType($"__builtin._DefaultRoutine<{futureResultType.FullName()}>") ?? throw new BabyPenguinException($"type '__builtin._DefaultRoutine<{futureResultType.FullName()}>' is not found.", null, code: ErrorCode.E_BUILTIN_MISSING);
            var DefaultRoutineConstructor = Model.ResolveSymbol($"__builtin._DefaultRoutine<{futureResultType.FullName()}>.new") ?? throw new BabyPenguinException($"symbol '__builtin._DefaultRoutine<{futureResultType.FullName()}>.new' is not found.", null, code: ErrorCode.E_BUILTIN_MISSING);

            var trueSymbol = AllocTempSymbol(Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), sourceLocation);
            var routineSymbol = AllocTempSymbol(DefaultRoutineType, sourceLocation);
            AddInstruction(new AssignLiteralToSymbolInstruction(sourceLocation, trueSymbol, Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), "true"));
            AddInstruction(new NewInstanceInstruction(sourceLocation, routineSymbol));
            AddInstruction(new FunctionCallInstruction(sourceLocation, DefaultRoutineConstructor, [routineSymbol, functionSymbol, trueSymbol], null));
            AddInstruction(new CastInstruction(sourceLocation, routineSymbol, targetSymbol.TypeInfo, targetSymbol));
            return targetSymbol;
        }

        public ISymbol AddMemberAccessExpression(MemberAccessExpression exp, ISymbol to, bool isVariableInitialize, out ISymbol? owner, out ISymbol? ownerBeforeImplicitConversion_)
        {
            // Interface-cast immediate-call exception (primitive interfaces
            // round): `cast<I>(prim).m(...)` — when the base is a cast to an
            // INTERFACE whose inner expression is a primitive (incl. string),
            // resolve the member on the INNER expression directly: the
            // primitive's vtable-attached impl (the `a.hash()` fallback below)
            // supplies the method, the receiver is the primitive value, and the
            // cast node is DROPPED — so AddCastExpression's standalone-cast
            // guard never sees it. The target interface must declare the
            // member (cast<IHash>(a).foo() may not reach a method some OTHER
            // primitive impl provides). Mirrors EmperorPenguin's
            // bind_member_access rewrite.
            if (exp.BaseExpression?.GetEffectiveExpression() is CastExpression bce
                && bce.SubExpression != null && bce.CastTypeSpecifier != null)
            {
                var castTarget = Model.ResolveType(bce.CastTypeSpecifier.Name, scope: this);
                if (castTarget?.TypeNode is IInterfaceNode ifaceNode)
                {
                    var innerQuiet = TryResolveExpressionTypeQuiet(bce.SubExpression);
                    if (innerQuiet?.TypeNode is BasicTypeNode)
                    {
                        var ifaceMethod = Model.ResolveShortSymbol(exp.Member!.Name, scope: ifaceNode);
                        if (ifaceMethod != null && ifaceMethod.IsFunction)
                        {
                            var innerVar = AddExpression(bce.SubExpression, false);
                            AddInstruction(new ReadMemberInstruction(exp.SourceLocation, ifaceMethod, innerVar, to, true));
                            owner = innerVar;
                            ownerBeforeImplicitConversion_ = innerVar;
                            return to;
                        }
                    }
                }
            }

            IType? ownerType;
            ISymbol? ownerBeforeImplicitConversion = null;
            ISymbol symbol;

            ResolveMemberAccessExpressionSymbol(exp, out ownerType, out symbol);

            if (ownerType == null)
            {
                // static access
                owner = null;
                ownerBeforeImplicitConversion_ = null;
                AddAssignmentExpression(new(symbol), to, isVariableInitialize, null, exp.SourceLocation);
                return to;
            }

            // A method call on a port (this.y.write(v)) needs the CHANNEL
            // object as its receiver — the bare-read payload conversion must
            // not apply to method receivers.
            ISymbol ownerSymbol;
            if (symbol.IsFunction
                && exp.BaseExpression!.GetEffectiveExpression() is MemberAccessExpression receiverPortMa
                && IsPortMemberAccess(receiverPortMa, out _, out var receiverPortField, out _))
            {
                var receiverOwner = AddExpression(receiverPortMa.BaseExpression!, false);
                ownerSymbol = AllocTempSymbol(receiverPortField.TypeInfo, exp.SourceLocation);
                AddInstruction(new ReadMemberInstruction(exp.SourceLocation, receiverPortField, receiverOwner, ownerSymbol, false));
            }
            else
            {
                ownerSymbol = AddExpression(exp.BaseExpression!, false);
            }
            var memberName = ownerSymbol.TypeInfo.FullName() + "." + exp.Member!.Name;
            var member = Model.ResolveSymbol(memberName, scope: this);

            if (member == null && ownerSymbol.TypeInfo.TypeNode is IVTableContainer cls)
            {
                // try implicit conversion to interface
                var implicitSymbol = cls.ImplementedInterfaces.Select(intf => Model.ResolveShortSymbol(exp.Member.Name, scope: intf)).FirstOrDefault(s => s != null);
                var implicitSymbolType = implicitSymbol?.Parent as ITypeNode ?? throw new BabyPenguinException($"can't get parent of symbol {implicitSymbol?.FullName()}", null, code: ErrorCode.E_INTERNAL);
                var temp = AllocTempSymbol(implicitSymbolType.ToType(Mutability.Mutable), exp.SourceLocation);
                AddCastExpression(new(ownerSymbol), temp, exp.SourceLocation);
                member = implicitSymbol;
                ownerBeforeImplicitConversion = ownerSymbol;
                ownerSymbol = temp;
            }

            if (member == null)
                throw new BabyPenguinException($"Cant resolve symbol '{exp.Member.Name}'", exp.Member.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);

            // RTL port access through a member read. Bare reads (f.y, this.x)
            // yield the channel's CURRENT slot — the payload value; the read
            // matrix allows outsiders to read outputs, but only the owning
            // module to read its inputs.
            if (ownerSymbol.TypeInfo.TypeNode != null && !member.IsFunction
                && PortRegistry.Find(ownerSymbol.TypeInfo.WithMutability(Mutability.Auto).FullName(), exp.Member!.Name) is PortMeta readMeta)
            {
                var isOwnPort = ownerSymbol.Name == "this";
                if (readMeta.IsInput && !isOwnPort)
                    throw new BabyPenguinException($"Cannot read input port '{exp.Member.Name}' of another module — inputs are only visible inside their module", exp.SourceLocation, code: ErrorCode.E_MUTABILITY);
                EmitPortSlotRead(ownerSymbol, member, readMeta, to, exp.SourceLocation);
                owner = ownerSymbol;
                ownerBeforeImplicitConversion_ = ownerSymbol;
                return to;
            }

            // Write-side matrix for method calls: driving a port through
            // this.y.write(v) / f.y.write(v) must obey the same rules as the
            // assignment sugar (inputs are connect-only; outputs are driven
            // by their owner only).
            if (member.IsFunction && IsSinkWriteMethod(member)
                && exp.BaseExpression!.GetEffectiveExpression() is MemberAccessExpression methodPortMa
                && IsPortMemberAccess(methodPortMa, out _, out var methodPortField, out var methodPortMeta))
            {
                var methodOnOwnPort = methodPortMa.BaseExpression is PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } mpb && mpb.Identifier!.Name == "this";
                if (methodPortMeta.IsInput)
                    throw new BabyPenguinException($"Cannot write input port '{methodPortField.Name}' — inputs are wired exclusively through connect", exp.SourceLocation, code: ErrorCode.E_MUTABILITY);
                if (!methodOnOwnPort)
                    throw new BabyPenguinException($"Cannot drive output port '{methodPortField.Name}' of another module from outside '{methodPortMa.BaseExpression!.BuildText()}'", exp.SourceLocation, code: ErrorCode.E_MUTABILITY);
                DriverRegistry.AddBodyDriver(methodPortMa.BaseExpression is not null ? ResolveExpressionType(methodPortMa.BaseExpression!).WithMutability(Mutability.Auto).FullName() : "", methodPortField.Name, Name, exp.SourceLocation);
            }

            if (ownerSymbol.TypeInfo.IsEnumType && !member.IsFunction)
                AddInstruction(new ReadEnumInstruction(exp.SourceLocation, ownerSymbol, to));
            else
                AddInstruction(new ReadMemberInstruction(exp.SourceLocation, member, ownerSymbol, to, member.IsFunction && !member.IsStatic));

            owner = ownerSymbol;
            ownerBeforeImplicitConversion_ = ownerBeforeImplicitConversion ?? owner;
            return to;
        }

        public void AddCastExpression(Or<CastExpression, ISymbol> from, ISymbol to, SourceLocation sourceLocation)
        {
            IType type;
            ISymbol tempSymbol;
            if (from.IsLeft)
            {
                var exp = from.Left!;
                if (ResolveExpressionType(exp).FullName() != to.TypeInfo.FullName())
                    throw new BabyPenguinException($"Cant cast type '{ResolveExpressionType(exp).FullName()}' to type '{to.TypeInfo.FullName()}'", exp.SourceLocation, code: ErrorCode.E_CAST_INVALID);

                // Basic (incl. string) → interface USER cast: the ONLY legal
                // form is the immediate-call receiver `cast<I>(p).m()` — the
                // AddMemberAccessExpression rewrite intercepts that shape
                // BEFORE the cast node ever reaches here (it is dropped
                // entirely). A cast standing alone (assignment, argument,
                // return, let-init, ...) is rejected; `let b : I = p` (no
                // cast) keeps failing the implicit-cast check as before. The
                // INTERNAL vtable-boxing casts (AddMemberAccessExpression's
                // primitive impl fallback) pass an ISymbol (from.IsRight) and
                // are NOT affected. Mirrors EmperorPenguin's bind_cast guard.
                var castInnerQuiet = TryResolveExpressionTypeQuiet(exp.SubExpression!);
                if (to.TypeInfo.IsInterfaceType && castInnerQuiet?.TypeNode is BasicTypeNode)
                    throw new BabyPenguinException($"Cant cast primitive '{castInnerQuiet.FullName()}' to interface '{to.TypeInfo.FullName()}': interface cast of a primitive is only allowed as the receiver of an immediate method call (cast<I>(p).m()); for true polymorphism use Box<T>", exp.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);

                tempSymbol = AddExpression(exp.SubExpression!, false);
                type = tempSymbol.TypeInfo;
            }
            else
            {
                tempSymbol = from.Right!;
                type = tempSymbol.TypeInfo;
            }

            if (type.FullName() == to.TypeInfo.FullName())
            {
                AddInstruction(new AssignmentInstruction(sourceLocation, tempSymbol, to));
                return;
            }

            if (type.IsInterfaceType)
            {
                AddInstruction(new CastInstruction(sourceLocation, tempSymbol, to.TypeInfo, to));
            }
            else if (type is IClassNode cls)
            {
                if (to.TypeInfo.IsClassType)
                {
                    throw new BabyPenguinException($"Cant cast class type to class type", sourceLocation, code: ErrorCode.E_CAST_INVALID);
                }
                else if (to.TypeInfo.IsInterfaceType)
                {
                    // class to interface conversion
                    if (!cls.ImplementedInterfaces.Any(i => i.FullName() == to.TypeInfo.FullName()))
                        throw new BabyPenguinException($"Cant cast class {cls.FullName()} to interface '{to.TypeInfo.FullName()}'", sourceLocation, code: ErrorCode.E_CAST_INVALID);

                    AddInstruction(new CastInstruction(sourceLocation, tempSymbol, to.TypeInfo, to));
                }
            }
            else
            {
                // TODO: deal with basic types
                AddInstruction(new CastInstruction(sourceLocation, tempSymbol, to.TypeInfo, to));
            }
        }

        public void AddAssignmentExpression(Or<ISyntaxExpression, ISymbol> from, ISymbol to, bool isInitial, ISymbol? memberOwner = null, SourceLocation? sourceLocation = null, ISyntaxExpression? fromSyntax = null)
        {
            var loc = sourceLocation ?? SourceLocation.Empty();
            // The syntax of the stored value when the value was already bound to
            // a symbol by the caller (the assignment-statement path binds its
            // RHS up front): needed to recognise a literal or a computed integer
            // expression, which the symbol alone cannot tell.
            var sourceSyntax = from.IsLeft ? from.Left : fromSyntax;

            void WriteValue(ISymbol value)
            {
                if (memberOwner != null)
                {
                    if (memberOwner.TypeInfo.IsEnumType)
                        AddInstruction(new WriteEnumInstruction(loc, value, memberOwner));
                    else
                        AddInstruction(new WriteMemberInstruction(loc, to, value, memberOwner));
                }
                else
                {
                    AddInstruction(new AssignmentInstruction(loc, value, to));
                }
            }

            // An integer literal stored into an integer slot takes the slot's
            // type by VALUE (F2i: the unannotated literal default is i32). The
            // literal is emitted straight into the destination in the
            // destination's type — no temp + cast — which is what keeps
            // `return 5;` in an `i8` function and `x = 5;` where x is a
            // narrow/unsigned variable legal. A FIELD write still needs the value
            // in a register (WRMBR), so it goes through a temp of the slot type.
            if (sourceSyntax != null && LiteralFitsTarget(sourceSyntax, to.TypeInfo))
            {
                if (memberOwner == null && from.IsLeft)
                {
                    AddExpression(sourceSyntax, false, to);
                    CheckAssignmentMutability(to, to, isInitial, sourceLocation);
                    return;
                }
                var litTemp = AllocTempSymbol(to.TypeInfo, loc);
                AddExpression(sourceSyntax, false, litTemp);
                WriteValue(CheckAssignmentMutability(to, litTemp, isInitial, sourceLocation));
                return;
            }

            var fromSymbol = from.IsLeft ? AddExpression(from.Left!, false) : from.Right!;
            if (fromSymbol.TypeNode?.FullName() != to.TypeNode?.FullName())
            {
                if (fromSymbol.TypeInfo.CanImplicitlyCastTo(to.TypeInfo))
                {
                    var temp = AllocTempSymbol(to.TypeInfo, loc);
                    AddInstruction(new CastInstruction(loc, fromSymbol, to.TypeInfo, temp));
                    fromSymbol = temp;
                }
                else if (IntegerTypeRange(to.TypeNode) is not null && fromSymbol.TypeInfo.IsIntType
                    && sourceSyntax != null && IsComputedExpr(sourceSyntax))
                {
                    // A COMPUTED integer expression narrows by truncation (the
                    // pre-F2i semantics — see AddExpression); a leaf value or a
                    // literal stays strictly checked.
                    var temp = AllocTempSymbol(to.TypeInfo, loc);
                    AddInstruction(new CastInstruction(loc, fromSymbol, to.TypeInfo, temp));
                    fromSymbol = temp;
                }
                else
                    throw new BabyPenguinException($"Cant assign type '{fromSymbol.TypeInfo.FullName()}' to type '{to.TypeInfo.FullName()}'", sourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
            }

            WriteValue(CheckAssignmentMutability(to, fromSymbol, isInitial, sourceLocation, sourceSyntax));
        }

        /// <summary>
        /// The mutability check performed before a value is written into its target —
        /// shared by the plain assignment (AddAssignmentExpression) and by a compound
        /// assignment on a member (`a.b += v`):
        ///  <list type="bullet">
        /// <item>target immutable and not an initialization => E_MUTABILITY (a temp
        /// target is never checked);</item>
        /// <item>target mutable, source immutable => DEEP value types pass (a copy
        /// cannot reach a shared object; a deep value CLASS is still copied through
        /// its ICopy implementation); anything else => E_MUTABILITY.</item>
        /// </list>
        /// The source's mutability is judged on its TYPE VIEW (an explicitly immutable
        /// type is rejected, an Auto one is not) — see <see cref="SourceViewMutability"/>
        /// for the one place the syntax refines it (a member read follows its base).
        /// Returns the symbol that is actually written into the target (the copied temp
        /// when the ICopy path was taken).
        /// </summary>
        private ISymbol CheckAssignmentMutability(ISymbol to, ISymbol fromSymbol, bool isInitial, SourceLocation? sourceLocation,
            ISyntaxExpression? fromSyntax = null)
        {
            if (to.IsTemp)
                return fromSymbol;

            if (to.IsMutable == Mutability.Immutable)
            {
                if (!isInitial)
                    throw new BabyPenguinException($"Cant assign to immutable symbol '{to.FullName()}'", sourceLocation, code: ErrorCode.E_MUTABILITY);
            }
            else if (SourceViewMutability(fromSyntax, fromSymbol.TypeInfo) == Mutability.Immutable)
            {
                // to is mutable, from is an explicitly immutable view
                if (TypeStructure.IsDeepValueType(fromSymbol.TypeInfo))
                {
                    // A deep value type is a COPY: primitives are stored directly, a
                    // deep value class is copied through its ICopy implementation (the
                    // only path that ever carries a mutable view of a copy). An enum /
                    // value class whose contents are all value types has nothing to
                    // share, so a plain assignment is already the copy.
                    if (!fromSymbol.TypeInfo.IsSimpleValueType
                        && fromSymbol.TypeInfo.TypeNode is IVTableContainer deepVc
                        && deepVc.ImplementedInterfaces.FirstOrDefault(i => i.FullName() == $"__builtin.ICopy<{to.TypeInfo.WithMutability(Mutability.Immutable).FullName()}>") is IInterfaceNode deepICopy)
                    {
                        fromSymbol = EmitCopyThroughICopy(deepICopy, fromSymbol, to, sourceLocation);
                    }
                }
                else
                {
                    throw new BabyPenguinException(
                        $"Cannot store an immutable value '{fromSymbol.FullName()}' of type '{fromSymbol.TypeInfo}' into the mutable slot '{to.FullName()}' of type '{to.TypeInfo}': the slot would hold a writable view of a shared object the source exposes read-only; declare the source as a 'mut' binding, let the producer return a 'mut' view, or declare the shared object's field/payload `mut`",
                        sourceLocation, code: ErrorCode.E_MUTABILITY);
                }
            }

            return fromSymbol;
        }

        /// <summary>
        /// Emit the ICopy.copy call that turns a DEEP value-class source into an
        /// independent value for a mutable slot (the pre-existing copy path).
        /// </summary>
        private ISymbol EmitCopyThroughICopy(IInterfaceNode copyInterface, ISymbol fromSymbol, ISymbol to, SourceLocation? sourceLocation)
        {
            var temp = AllocTempSymbol(to.TypeInfo, sourceLocation ?? SourceLocation.Empty());
            var copyFunc = Model.ResolveSymbol(copyInterface.FullName() + ".copy", s => s.IsFunction) ??
                throw new BabyPenguinException($"Cant resolve function '{copyInterface.FullName()}.copy'", sourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
            AddInstruction(new FunctionCallInstruction(sourceLocation ?? SourceLocation.Empty(), copyFunc, [fromSymbol], temp));
            return temp;
        }

        /// <summary>
        /// The mutability of the VALUE a store reads (the F7 store rule's "source
        /// view"). The TYPE is authoritative when it carries an explicit flavor: an
        /// immutable call result / declared return type is rejected, a `new` /
        /// `cast&lt;mut T&gt;` producer is accepted. An Auto (unannotated) type carries no
        /// declared view and is never rejected — with ONE refinement: a MEMBER read
        /// whose own type is Auto follows its BASE's view, so an Auto field read
        /// through an immutable base is an immutable view (EmperorPenguin computes
        /// the same view on the bound member-access type in bind_member_access).
        /// Without this the declared Auto type would hide the read-only view.
        /// </summary>
        private Mutability SourceViewMutability(ISyntaxExpression? valueSyntax, IType valueType)
        {
            if (valueType.IsMutable != Mutability.Auto)
                return valueType.IsMutable;
            var effective = valueSyntax is Expression e ? e.GetEffectiveExpression() : valueSyntax;
            if (effective is not MemberAccessExpression ma)
                return Mutability.Auto;
            try
            {
                ResolveMemberAccessExpressionSymbol(ma, out var ownerType, out var member);
                if (ownerType == null)
                    return Mutability.Auto; // static access: the declared view stands
                // ResolveSymbol derives the member's proxy view from the base's
                // mutability prefix (a MutableSymbolProxy wraps every Auto member
                // read); a declared mut/!mut member keeps its own view.
                if (member is MutableSymbolProxy proxy)
                    return proxy.IsMutable;
                return member.IsMutable;
            }
            catch (BabyPenguinException)
            {
                // Resolution already succeeded when the expression was bound; keep
                // the type view rather than turning a diagnostic into a crash.
                return Mutability.Auto;
            }
        }

        /// <summary>
        /// The store-site mutability rule (F7), used by every place that binds a
        /// value into a TYPED slot (let init, field init, match bindings, break
        /// values): storing an explicitly immutable reference view into a `mut T`
        /// slot would hand out a writable view of an object the source exposes
        /// read-only. Deep value types are copies and stay legal; a non-`mut` slot
        /// imposes nothing; an Auto value view is never rejected.
        /// </summary>
        private void CheckStoreMutability(IType slotType, ISyntaxExpression? valueSyntax, IType valueType,
            SourceLocation? sourceLocation, string slotDescription)
        {
            if (slotType.IsMutable != Mutability.Mutable)
                return;
            if (SourceViewMutability(valueSyntax, valueType) != Mutability.Immutable)
                return;
            if (TypeStructure.IsDeepValueType(valueType))
                return;
            throw new BabyPenguinException(
                $"Cannot store an immutable value of type '{valueType}' into the mutable {slotDescription} of type '{slotType}': the slot would hold a writable view of a shared object the source exposes read-only; declare the source as a 'mut' binding, let the producer return a 'mut' view, or declare the shared object's field/payload `mut`",
                sourceLocation, code: ErrorCode.E_MUTABILITY);
        }

        /// <summary>
        /// The RETURN-value store (F7): the declared return type is the slot. An
        /// immutable reference value returned from a `-> mut T` function would let
        /// the caller mutate an object the callee handed out read-only.
        /// </summary>
        private void CheckReturnMutability(ISymbol value, ISyntaxExpression? valueSyntax, SourceLocation? sourceLocation)
        {
            if (ReturnTypeInfo.IsMutable != Mutability.Mutable)
                return;
            if (SourceViewMutability(valueSyntax, value.TypeInfo) != Mutability.Immutable)
                return;
            if (TypeStructure.IsDeepValueType(value.TypeInfo))
                return;
            throw new BabyPenguinException(
                $"Cannot return an immutable value of type '{value.TypeInfo}' from '{FullName()}' (declared return type '{ReturnTypeInfo}'): the caller would get a writable view of an object exposed read-only here; return a 'mut' binding or declare the producer's return type 'mut'",
                sourceLocation, code: ErrorCode.E_MUTABILITY);
        }

        /// <summary>The inclusive value range of an integer type, or null for a non-integer type.</summary>
        private static (decimal min, decimal max)? IntegerTypeRange(ITypeNode? node)
        {
            return node?.Type switch
            {
                TypeEnum.I8 => ((decimal)sbyte.MinValue, (decimal)sbyte.MaxValue),
                TypeEnum.I16 => ((decimal)short.MinValue, (decimal)short.MaxValue),
                TypeEnum.I32 => ((decimal)int.MinValue, (decimal)int.MaxValue),
                TypeEnum.I64 => ((decimal)long.MinValue, (decimal)long.MaxValue),
                TypeEnum.U8 => (0m, (decimal)byte.MaxValue),
                TypeEnum.U16 => (0m, (decimal)ushort.MaxValue),
                TypeEnum.U32 => (0m, (decimal)uint.MaxValue),
                TypeEnum.U64 => (0m, (decimal)ulong.MaxValue),
                _ => null
            };
        }

        /// <summary>
        /// The value of a plain decimal integer literal, or null when the text is
        /// not an integer (a char literal, a float, a string, a 21+-digit value).
        /// A negated literal is a unary expression over a positive literal, so
        /// the sign is only ever carried by the text of an already-signed value.
        /// </summary>
        private static decimal? IntegerLiteralValue(string literalText)
        {
            var text = literalText.StartsWith('-') ? literalText[1..] : literalText;
            if (text.Length == 0 || !text.All(char.IsAsciiDigit)) return null;
            if (!ulong.TryParse(text, out var magnitude)) return null;
            return literalText.StartsWith('-') ? -(decimal)magnitude : (decimal)magnitude;
        }

        /// <summary>
        /// The integer VALUE of a literal expression, including one negated by a
        /// unary minus (`-1` binds as a unary minus over the literal `1`, and the
        /// rule judges a negated literal by its signed value). Null for anything
        /// that is not an integer literal (a char / float / string literal, a
        /// variable, a computed expression).
        /// </summary>
        private static decimal? LiteralIntegerValue(ISyntaxExpression expression)
        {
            if (expression is PrimaryExpression pe && pe.PrimaryExpressionType == PrimaryExpression.Type.Constant)
                return IntegerLiteralValue(pe.Literal!);
            if (expression is UnaryExpression ue && ue.HasUnaryOperator
                && ue.UnaryOperator == UnaryOperatorEnum.Minus
                && ue.SubExpression is PrimaryExpression inner
                && inner.PrimaryExpressionType == PrimaryExpression.Type.Constant
                && IntegerLiteralValue(inner.Literal!) is { } magnitude)
                return -magnitude;
            return null;
        }

        /// <summary>True when `expression` is an integer literal (optionally negated)
        /// whose signed value fits the integer type of `target`.</summary>
        private static bool LiteralFitsTarget(ISyntaxExpression expression, IType target)
        {
            if (IntegerTypeRange(target.TypeNode) is not { } range) return false;
            if (LiteralIntegerValue(expression) is not { } value) return false;
            return value >= range.min && value <= range.max;
        }

        /// <summary>
        /// True when `e` is a COMPUTED expression (arithmetic / bitwise /
        /// comparison / logical / unary / cast / if / code block / while /
        /// match), as opposed to a leaf value (a variable, a field read, a call
        /// result) or a literal. A computed integer expression handed to a
        /// narrower integer slot narrows by truncation — the semantics before
        /// integer literals defaulted to i32, which the type-check rules keep
        /// (EmperorPenguin's `is_computed_expr` escape hatch does the same).
        /// </summary>
        private static bool IsComputedExpr(ISyntaxExpression e) => e switch
        {
            AdditiveExpression or MultiplicativeExpression or BitWiseOrExpression
                or BitwiseXorExpression or BitwiseAndExpression or RelationalExpression
                or EqualityExpression or LogicalAndExpression or LogicalOrExpression
                or UnaryExpression or CastExpression or IfExpression or CodeBlockExpression
                or WhileExpression or MatchExpression => true,
            Expression exp => IsComputedExpr(exp.SubExpression!),
            PostfixExpression pe => pe.PostfixExpressionType switch
            {
                PostfixExpression.Type.PrimaryExpression => IsComputedExpr(pe.SubPrimaryExpression!),
                _ => false,
            },
            PrimaryExpression pe => pe.PrimaryExpressionType switch
            {
                PrimaryExpression.Type.ParenthesizedExpression => IsComputedExpr(pe.ParenthesizedExpression!),
                PrimaryExpression.Type.CodeBlockExpression => true,
                PrimaryExpression.Type.IfExpression => true,
                PrimaryExpression.Type.WhileExpression => true,
                PrimaryExpression.Type.Cast => true,
                PrimaryExpression.Type.MatchExpression => true,
                _ => false,
            },
            _ => false,
        };

        /// <summary>
        /// An integer literal stored into a typed slot is judged by its VALUE, not
        /// by the (narrow) type the literal itself was given: `let x : i8 = 200;`
        /// compiled and stored a truncated value, and so did
        /// `let x : i64 = 18446744073709551615;`.
        /// Runs before the literal instruction is emitted, for every storing
        /// site that binds a literal into a typed slot: let / assignment /
        /// field write / argument / return all funnel through AddExpression.
        /// </summary>
        private void CheckIntegerLiteralFits(string literalText, ISymbol? to, SourceLocation location)
        {
            if (to == null) return;
            var targetNode = to.TypeInfo.TypeNode;
            if (IntegerTypeRange(targetNode) is not { } range) return;
            if (IntegerLiteralValue(literalText) is not { } value) return;

            if (value < range.min || value > range.max)
                throw new BabyPenguinException(
                    $"Literal '{literalText}' does not fit type '{targetNode!.Name}' (range {range.min}..{range.max})",
                    location, code: ErrorCode.E_TYPE_MISMATCH);
        }

        // ===================== Native array binding layer =====================
        //
        // `T[]` element access goes through MAGIC METHODS (at/set/size/iter/
        // iter_mut) that have no penguin declaration on the array type itself.
        // The binding layer intercepts three call shapes:
        //   1. compiler-known intrinsics `__builtin.__array_new/get/set/len/
        //      fill/copy_range(...)` — lowered directly to semantic array
        //      instructions (no symbol exists; only stdlib internals call them)
        //   2. member calls on an array receiver `a.at(i)/a.set(i,v)/a.size()/
        //      a.iter()/a.iter_mut()` — routed to the mirrored stdlib class
        //      `__builtin.__ArrayBuiltin<T>` (bounds checks live in penguin source)
        //   3. array constructors `create_array(len, fill)` / `create_array_with(
        //      len, f)` — routed to `__ArrayBuiltin<T>.create/create_with`; the
        //      element type comes from the assignment target's annotation

        private string? MatchArrayIntrinsicName(string text)
        {
            var t = text.StartsWith("__builtin.") ? text["__builtin.".Length..] : text;
            if (!t.StartsWith("__array_"))
                return null;
            var op = t["__array_".Length..];
            return op is "new" or "get" or "set" or "len" or "fill" or "copy_range"
                ? $"__builtin.__array_{op}"
                : null;
        }

        private static bool IsArrayCtorName(string text)
            => ParseArrayCtorCallee(text) != null;

        /// <summary>
        /// Parse an array-constructor callee, optionally carrying an EXPLICIT
        /// element type in angle brackets: `create_array&lt;S&gt;(len, fill)` →
        /// ("create_array", "S"). Nested element generics keep their brackets
        /// (`create_array&lt;array&lt;u8&gt;&gt;` → elemText "array&lt;u8&gt;"); a leading
        /// `mut ` on the element is KEPT — it is the element's mutable read
        /// view (F3-A), resolved by the caller. Null when the text is not an
        /// array constructor — the historical bare spellings return a null
        /// elemText and keep the target/fill inference path.
        /// </summary>
        private static (string ctorName, string? elemText)? ParseArrayCtorCallee(string text)
        {
            var bare = text.StartsWith("__builtin.") ? text["__builtin.".Length..] : text;
            var lt = bare.IndexOf('<');
            string name = bare;
            string? elemText = null;
            if (lt >= 0 && bare.EndsWith('>'))
            {
                elemText = bare[(lt + 1)..^1].Trim();
                name = bare[..lt];
            }
            return name is "create_array" or "create_array_with"
                ? (name, elemText)
                : null;
        }

        /// <summary>Two-tier M2: the write-point promotion intrinsic
        /// (`__gc_promote` / `__builtin.__gc_promote`) — a no-op on the
        /// single-threaded BP VM, emitted for real only by EmperorPenguin's
        /// IRGenerator.</summary>
        private static bool IsGcPromoteCall(FunctionCallExpression exp)
        {
            var text = exp.Callee switch
            {
                PrimaryExpression pe when pe.IsSimple => pe.Text,
                MemberAccessExpression ma => ma.Text,
                _ => "",
            };
            return text is "__gc_promote" or "__builtin.__gc_promote";
        }

        /// <summary>The array type's node when <paramref name="type"/> is an
        /// array (null otherwise). The node carries the element's own
        /// mutability: <see cref="ArrayTypeNode.ElementNode"/> is the element
        /// type node, <see cref="ArrayTypeNode.ElementType"/> its read view
        /// and <see cref="ArrayTypeNode.ElementText"/> the angle-bracket text.</summary>
        private static ArrayTypeNode? ArrayElementOf(IType? type)
        {
            if (type != null && type.Type == TypeEnum.Array && type.TypeNode is ArrayTypeNode an)
                return an;
            return null;
        }

        /// <summary>
        /// The VALUE/REFERENCE test the for-loop mutability rule (R3) uses:
        /// may a mutable loop variable be a mutable COPY of this element type?
        /// Value types: primitives (including string and char; function types
        /// excluded), enums, and classes classified as value classes
        /// (IValueType, explicit or auto-classified). Reference types:
        /// reference classes, interfaces, arrays and function types.
        /// Mirrors EmperorPenguin's <c>BoundType.is_value_type()</c>.
        /// </summary>
        private static bool IsValueTypeElement(IType type)
        {
            var node = type.TypeNode;
            if (node == null) return false;
            if (type.IsFunctionType) return false;
            if (node is BasicTypeNode) return true;
            if (node is IEnumNode) return true;
            if (node is IClassNode cls) return IRTypeClassifier.IsValueClassIncludingAuto(cls);
            return false;
        }

        /// <summary>
        /// Extract the element type of an iterator TYPE for the `iter_mut()`
        /// call-site rule (R1): the LAST type argument of the returned iterator
        /// type (`IIterator&lt;mut T&gt;`). A type that is not an iterator or
        /// carries no element type is undecidable and returns null (the caller
        /// skips the check rather than guessing).
        /// </summary>
        private static IType? IteratorElementType(IType? type)
        {
            if (type == null) return null;
            if (!type.WithMutability(Mutability.Auto).FullName().StartsWith("__builtin.IIterator<"))
                return null;
            return type.GenericArguments.LastOrDefault();
        }

        /// <summary>
        /// R1 check for a USER-WRITTEN `iter_mut()` member call: callable only
        /// when the returned iterator's ELEMENT type is mutable
        /// (`IIterator&lt;mut T&gt;`). The receiver's own mutability plays no
        /// part (`List&lt;mut T&gt;` allows `iter_mut()` on an immutable list
        /// binding; `List&lt;T&gt;` never does). A return type that cannot be
        /// resolved to an iterator element is left unjudged — the check must
        /// never reject a legitimate container for lack of info.
        /// </summary>
        private static void CheckIterMutCall(MemberAccessExpression memberAccess, ISymbol funcVar, SourceLocation location)
        {
            if (memberAccess.Member?.Name != "iter_mut")
                return;
            var funcType = funcVar.TypeInfo;
            if (funcType == null || !funcType.IsFunctionType || funcType.GenericArguments.Count == 0)
                return;
            var elem = IteratorElementType(funcType.GenericArguments[0]);
            if (elem == null || elem.IsMutable == Mutability.Mutable)
                return;
            throw new BabyPenguinException(
                $"Cannot call 'iter_mut': the iterator's element type {elem.FullName()} is immutable — iter_mut requires a mutable element type (use a container of `mut T`, e.g. List<mut T>) or iter()",
                location, code: ErrorCode.E_TYPE_MISMATCH);
        }

        /// <summary>Resolve the specialized `__builtin.__ArrayBuiltin&lt;Elem&gt;` class node.
        /// <paramref name="elemText"/> is the element's type text in angle
        /// brackets — `mut T` for a mutable element view, so read paths
        /// (`at`/`iter`/`iter_mut`) yield `Option&lt;mut T&gt;` /
        /// `IIterator&lt;mut T&gt;`.</summary>
        private IClassNode? ResolveArrayBuiltinClass(string elemText)
        {
            return Model.ResolveTypeNode($"__builtin.__ArrayBuiltin<{elemText}>") as IClassNode;
        }

        private ISymbol ResolveArrayBuiltinMethod(string elemText, string methodName, SourceLocation location, ISyntaxExpression callSite)
        {
            var opsClass = ResolveArrayBuiltinClass(elemText)
                ?? throw new BabyPenguinException($"Cant resolve builtin array operations class '__builtin.__ArrayBuiltin<{elemText}>'", location, code: ErrorCode.E_BUILTIN_MISSING);
            var method = Model.ResolveShortSymbol(methodName, s => s.IsFunction, scope: opsClass)
                ?? throw new BabyPenguinException($"Cant resolve array method '{methodName}' on __builtin.__ArrayBuiltin<{elemText}>", location, code: ErrorCode.E_RESOLVE_SYMBOL);
            return method;
        }

        /// <summary>
        /// Entry check for the array binding layer: does this call expression
        /// need array-specific lowering? (intrinsic name / array-receiver
        /// member call / create_array(_with)).
        /// </summary>
        private bool IsArrayBoundCall(FunctionCallExpression exp)
        {
            if (exp.Callee is PrimaryExpression pe && pe.IsSimple && (MatchArrayIntrinsicName(pe.Text) != null || IsArrayCtorName(pe.Text)))
                return true;
            if (exp.Callee is MemberAccessExpression ma)
            {
                if (MatchArrayIntrinsicName(ma.Text) != null || IsArrayCtorName(ma.Text))
                    return true;
                if (ma.Member?.Name is "at" or "set" or "size" or "iter" or "iter_mut")
                {
                    var baseType = TryResolveExpressionTypeQuiet(ma.BaseExpression!);
                    return baseType?.Type == TypeEnum.Array;
                }
            }
            return false;
        }

        /// <summary>ResolveExpressionType that returns null instead of throwing
        /// (used to sniff array receivers without polluting diagnostics).</summary>
        private IType? TryResolveExpressionTypeQuiet(ISyntaxExpression expression)
        {
            try
            {
                return ResolveExpressionType(expression);
            }
            catch (BabyPenguinException)
            {
                return null;
            }
        }

        /// <summary>
        /// Lower an array-bound call. Returns the result symbol, or null when
        /// the shape turned out not to be array-related after deeper
        /// inspection (caller falls back to the generic path).
        /// </summary>
        private ISymbol? AddArrayCallExpression(FunctionCallExpression exp, bool isVariableInitialize, ISymbol? targetSymbol)
        {
            var loc = exp.SourceLocation;

            // --- 1. compiler-known intrinsics ---
            string? intrinsic = null;
            if (exp.Callee is PrimaryExpression pe && pe.IsSimple)
                intrinsic = MatchArrayIntrinsicName(pe.Text);
            else if (exp.Callee is MemberAccessExpression ma0)
                intrinsic = MatchArrayIntrinsicName(ma0.Text);
            if (intrinsic != null)
            {
                return AddArrayIntrinsicCall(intrinsic, exp, targetSymbol);
            }

            if (exp.Callee is MemberAccessExpression ma)
            {
                // --- 2. member call on array receiver ---
                var baseType = TryResolveExpressionTypeQuiet(ma.BaseExpression!);
                if (baseType?.Type == TypeEnum.Array && ArrayElementOf(baseType) is ArrayTypeNode elemInfo)
                {
                    var methodName = ma.Member!.Name;
                    // `set` is the STRUCTURAL write path: replacing an element
                    // needs a mutable ARRAY view (R4/M1 — the container rule).
                    // `iter_mut` is judged by the ELEMENT view instead (R1):
                    // it is callable exactly when the elements are mutable
                    // (`array<mut T>`), independent of the array binding's own
                    // mutability. at/size/iter are read-only on any binding.
                    if (methodName is "set" && baseType.IsMutable == Mutability.Immutable)
                        throw new BabyPenguinException(
                            $"Cannot call '{methodName}' on an immutable array binding: writing to a native array requires a mut reference (at/size/iter work on any binding)",
                            loc, code: ErrorCode.E_TYPE_MISMATCH);
                    if (methodName is "iter_mut" && elemInfo.ElementMutability != Mutability.Mutable)
                        throw new BabyPenguinException(
                            $"Cannot call 'iter_mut' on 'array<{elemInfo.ElementText}>': iter_mut requires a mutable element type (use a container of `mut T`, e.g. array<mut T>) or iter()",
                            loc, code: ErrorCode.E_TYPE_MISMATCH);
                    var methodSym = ResolveArrayBuiltinMethod(elemInfo.ElementText, methodName, loc, exp);
                    var argSyms = new List<ISymbol> { AddExpression(ma.BaseExpression!, false) };
                    argSyms.AddRange(AddCallArguments(methodSym.TypeInfo, exp.ArgumentsExpression, loc, firstParamOffset: 2));
                    // Slot 0 is the receiver, not a written argument; every other
                    // slot is an ordinary argument and obeys the call-boundary
                    // mutability rule (F7 removed the F3-A value-slot exemption:
                    // an immutable T may not be stored into an `array<mut T>`).
                    var converted = convertParamsForSymbol(methodSym, argSyms, loc, receiverCount: 1);
                    var to = targetSymbol ?? AllocTempSymbol(ResolveExpressionType(exp), loc);
                    AddInstruction(new FunctionCallInstruction(loc, methodSym, converted, to));
                    return to;
                }

                // --- 3a. qualified constructors `__builtin.create_array(...)`
                // (the explicit-element spelling `create_array<S>(...)` lands
                // here too — the identifier's raw text carries the arg list) ---
                if (ParseArrayCtorCallee(ma.Text) is { } qctor)
                    return AddArrayCtorCall(exp, qctor.ctorName, targetSymbol, qctor.elemText);
                return null;
            }

            // --- 3b. bare constructors `create_array(...)` /
            // `create_array<S>(...)` ---
            if (exp.Callee is PrimaryExpression pe2 && pe2.IsSimple && ParseArrayCtorCallee(pe2.Text) is { } ctor)
                return AddArrayCtorCall(exp, ctor.ctorName, targetSymbol, ctor.elemText);

            return null;
        }

        private List<ISymbol> convertParamsForSymbol(ISymbol funcSym, List<ISymbol> paramVars, SourceLocation sourceLocation, int receiverCount = 0,
            bool checkArgumentMutability = true)
        {
            return convertParams(funcSym.TypeInfo, paramVars, sourceLocation, receiverCount, checkArgumentMutability);
        }

        /// <summary>
        /// True when `e` is an integer literal, possibly negated by a unary minus
        /// (char / float / string literals are not: the unannotated i32 default
        /// only applies to integers).
        /// </summary>
        private static bool IsIntegerLiteralExpr(ISyntaxExpression e) =>
            LiteralIntegerValue(e) != null;

        /// <summary>The declared type of argument `argIndex` in a function type
        /// (`[return, param0, param1, ...]`), or null when out of range.</summary>
        private static IType? ParameterTypeAt(IType funcType, int argIndex, int firstParamOffset)
        {
            var pi = argIndex + firstParamOffset;
            return pi >= 0 && pi < funcType.GenericArguments.Count ? funcType.GenericArguments[pi] : null;
        }

        /// <summary>
        /// Bind one call argument. An integer literal takes the parameter's
        /// integer type by VALUE when it fits (F2i): the unannotated literal
        /// default is i32, which a narrower or unsigned parameter would
        /// otherwise reject (`create_array(3, 7)`, `f(5)` for `v: u8`). One
        /// that does not fit keeps its own type, so convertParams reports the
        /// usual error.
        /// </summary>
        private ISymbol BindArgument(ISyntaxExpression e, IType? expectedParamType, SourceLocation location)
        {
            if (expectedParamType != null && LiteralFitsTarget(e, expectedParamType))
            {
                var slot = AllocTempSymbol(expectedParamType, location);
                AddExpression(e, false, slot);
                return slot;
            }
            return AddExpression(e, false);
        }

        /// <summary>
        /// Bind `value` for storage into a slot of type `slotType`: an integer
        /// literal that fits the slot takes the slot's integer type (F2i — the
        /// unannotated default is i32), and a COMPUTED integer expression is
        /// bound in the slot's type (narrowing by truncation). Everything else is
        /// bound context-free, leaving the caller's own cast/check in charge.
        /// </summary>
        ISymbol BindValueForSlot(ISyntaxExpression value, IType slotType, bool isVariableInitialize, SourceLocation location)
        {
            if (slotType.IsIntType && (LiteralFitsTarget(value, slotType) || IsComputedExpr(value)))
            {
                // AddExpression writes INTO the slot (a literal directly, a
                // computed value through its own temp + cast) but returns the
                // inner temp — the caller wants the slot symbol.
                var slot = AllocTempSymbol(slotType, location);
                AddExpression(value, isVariableInitialize, slot);
                return slot;
            }
            return AddExpression(value, isVariableInitialize);
        }

        /// <summary>
        /// The right operand of a compound assignment (`x += 1`), converted to
        /// the target's type: an integer literal takes that type by value (F2i —
        /// the unannotated default is i32) and anything else is implicitly cast
        /// (a computed integer truncates). Without the conversion the binary op
        /// would mix widths (`u64 += i32`) — C# rejects `ulong + int` as
        /// ambiguous and LLVM would need a mismatched operand.
        /// </summary>
        ISymbol CompoundAssignOperand(ISyntaxExpression rhsSyntax, ISymbol preBound, IType targetType, SourceLocation location)
        {
            var operand = LiteralFitsTarget(rhsSyntax, targetType)
                ? BindValueForSlot(rhsSyntax, targetType, false, location)
                : preBound;
            if (operand.TypeInfo.FullName() != targetType.FullName())
            {
                var cast = AllocTempSymbol(targetType, location);
                AddAssignmentExpression(new(operand), cast, false, null, location, rhsSyntax);
                operand = cast;
            }
            return operand;
        }

        /// <summary>Bind every argument of a call whose callee type is already known.</summary>
        private List<ISymbol> AddCallArguments(IType funcType, IReadOnlyList<ISyntaxExpression> args, SourceLocation location, int firstParamOffset = 1)
        {
            var result = new List<ISymbol>(args.Count);
            for (var i = 0; i < args.Count; i++)
                result.Add(BindArgument(args[i], ParameterTypeAt(funcType, i, firstParamOffset), location));
            return result;
        }

        /// <summary>
        /// Bind every argument once the callee type is known, reusing the
        /// symbols already bound for the non-literal arguments (an integer
        /// literal has no side effects, so deferring it is observationally
        /// equivalent — and lets it take the parameter's type).
        /// </summary>
        private List<ISymbol> AddDeferredCallArguments(IType funcType, IReadOnlyList<ISyntaxExpression> args,
            List<ISymbol?> preBound, SourceLocation location, int firstParamOffset = 1)
        {
            var result = new List<ISymbol>(args.Count);
            for (var i = 0; i < args.Count; i++)
                result.Add(preBound[i] ?? BindArgument(args[i], ParameterTypeAt(funcType, i, firstParamOffset), location));
            return result;
        }

        /// <summary>
        /// The argument-level mutability rule at a call boundary (F2d): a
        /// parameter declared `mut T` must not receive an argument whose type
        /// is explicitly immutable, unless the argument is a DEEP value type
        /// (a copy — the callee's writes cannot reach a shared object).
        /// Dropping mutability is always legal, and a parameter that is not
        /// `mut` imposes nothing. An unflavored (Auto) argument type is not
        /// "explicitly immutable" and is never rejected.
        /// <paramref name="slotKind"/> names the store site in the message;
        /// an enum variant payload is the same kind of boundary (F2d-b).
        /// </summary>
        private static void CheckArgumentMutability(ISymbol arg, IType paramType, SourceLocation sourceLocation,
            string slotKind = "parameter", string paramName = "", int paramIndex = -1)
        {
            if (paramType.IsMutable != Mutability.Mutable)
                return;
            if (arg.TypeInfo.IsMutable != Mutability.Immutable)
                return;
            if (TypeStructure.IsDeepValueType(arg.TypeInfo))
                return;
            throw new BabyPenguinException(
                $"Cannot pass immutable argument '{arg.FullName()}' of type '{arg.TypeInfo}' to a 'mut' {slotKind} of type '{paramType}': the callee could mutate a shared object; declare the argument as a 'mut' binding first",
                sourceLocation, code: ErrorCode.E_MUTABILITY);
        }

        /// <summary>
        /// Convert call-site argument symbols to the callee's parameter types
        /// (implicit casts insert a CastInstruction). Interface-level so the
        /// array binding layer shares it with the generic call path.
        /// <paramref name="receiverCount"/> is the number of leading
        /// positional slots that are a receiver rather than a written
        /// argument (constructors pass the `new` object as slot 0; array
        /// builtin methods pass the array): the argument mutability rule
        /// does not apply to them. <paramref name="checkArgumentMutability"/>
        /// stays true everywhere — the F3-A array value-slot exemption was
        /// removed when the store rule was unified (F7).
        /// </summary>
        private List<ISymbol> convertParams(IType funcType, List<ISymbol> paramVars, SourceLocation sourceLocation, int receiverCount = 0,
            bool checkArgumentMutability = true)
        {
            if (!funcType.IsFunctionType)
                throw new BabyPenguinException($"Function call expects function symbol, but got '{funcType}'", sourceLocation, code: ErrorCode.E_CALL_NOT_FUNCTION);

            if (funcType.GenericArguments.Count - 1 != paramVars.Count)
                throw new BabyPenguinException($"Function call expects {funcType.GenericArguments.Count - 1} parameters, but got {paramVars.Count}", sourceLocation, code: ErrorCode.E_CALL_ARITY);

            return paramVars.Select((p, i) =>
            {
                var expectedParamType = funcType.GenericArguments.ElementAt(i + 1);
                if (i >= receiverCount && checkArgumentMutability)
                    CheckArgumentMutability(p, expectedParamType, sourceLocation, "parameter", p.Name, i);
                if (p.TypeNode?.FullName() != expectedParamType.TypeNode?.FullName())
                {
                    if (p.TypeInfo.CanImplicitlyCastTo(expectedParamType))
                    {
                        var casted = AllocTempSymbol(expectedParamType, sourceLocation);
                        AddInstruction(new CastInstruction(sourceLocation, p, expectedParamType, casted));
                        return casted;
                    }
                    else throw new BabyPenguinException($"Cant cast type '{p.TypeInfo}' to '{expectedParamType}'", sourceLocation, code: ErrorCode.E_CAST_INVALID);
                }
                else
                    return p;
            }).ToList();
        }

        private ISymbol AddArrayIntrinsicCall(string intrinsic, FunctionCallExpression exp, ISymbol? targetSymbol)
        {
            var loc = exp.SourceLocation;
            var args = exp.ArgumentsExpression.Select(a => AddExpression(a, false)).ToList();
            var op = intrinsic["__builtin.__array_".Length..];

            switch (op)
            {
                case "new":
                    {
                        // element type comes from the assignment target
                        var target = targetSymbol
                            ?? throw new BabyPenguinException($"'__builtin.__array_new' requires a typed assignment target (e.g. `let a : mut T[] = ...`)", loc, code: ErrorCode.E_TYPE_INFERENCE);
                        var elemInfo = ArrayElementOf(target.TypeInfo)
                            ?? throw new BabyPenguinException($"Assignment target of '__builtin.__array_new' must be an array type, but got '{target.TypeInfo.FullName()}'", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        if (args.Count != 1)
                            throw new BabyPenguinException($"'__builtin.__array_new' expects 1 argument (length), got {args.Count}", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        AddInstruction(new ArrayNewZeroedInstruction(loc, args[0], target.TypeInfo, target));
                        return target;
                    }
                case "get":
                    {
                        if (args.Count != 2)
                            throw new BabyPenguinException($"'__builtin.__array_get' expects 2 arguments (array, index), got {args.Count}", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        var elemInfo = ArrayElementOf(args[0].TypeInfo)
                            ?? throw new BabyPenguinException($"First argument of '__builtin.__array_get' must be an array, but got '{args[0].TypeInfo.FullName()}'", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        // The result is the element's READ view: a mutable
                        // view for `array<mut T>` (so a read out of it can be
                        // passed on to a mutable slot / receive a mut-this
                        // call), the immutable default otherwise.
                        var to = targetSymbol != null && targetSymbol.TypeInfo.TypeNode == elemInfo.ElementNode
                            ? targetSymbol
                            : AllocTempSymbol(elemInfo.ElementType, loc);
                        AddInstruction(new ArrayGetInstruction(loc, args[0], args[1], to));
                        return to;
                    }
                case "set":
                    {
                        if (args.Count != 3)
                            throw new BabyPenguinException($"'__builtin.__array_set' expects 3 arguments (array, index, value), got {args.Count}", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        var elemInfo = ArrayElementOf(args[0].TypeInfo)
                            ?? throw new BabyPenguinException($"First argument of '__builtin.__array_set' must be an array, but got '{args[0].TypeInfo.FullName()}'", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        AddInstruction(new ArraySetInstruction(loc, args[0], args[1], args[2]));
                        return args[2];
                    }
                case "len":
                    {
                        if (args.Count != 1)
                            throw new BabyPenguinException($"'__builtin.__array_len' expects 1 argument (array), got {args.Count}", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        var to = targetSymbol?.TypeInfo.IsUnsignedIntType == true && targetSymbol.TypeInfo.Type == TypeEnum.U64
                            ? targetSymbol
                            : AllocTempSymbol(Model.BasicTypeNodes.U64.ToType(Mutability.Immutable), loc);
                        AddInstruction(new ArrayLenInstruction(loc, args[0], to));
                        return to;
                    }
                case "fill":
                    {
                        if (args.Count != 2)
                            throw new BabyPenguinException($"'__builtin.__array_fill' expects 2 arguments (array, value), got {args.Count}", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        AddInstruction(new ArrayFillInstruction(loc, args[0], args[1]));
                        return args[1];
                    }
                case "copy_range":
                    {
                        if (args.Count != 3)
                            throw new BabyPenguinException($"'__builtin.__array_copy_range' expects 3 arguments (dst, src, count), got {args.Count}", loc, code: ErrorCode.E_TYPE_MISMATCH);
                        AddInstruction(new ArrayCopyRangeInstruction(loc, args[0], args[1], args[2]));
                        return args[2];
                    }
                default:
                    throw new BabyPenguinException($"Unknown array intrinsic '{intrinsic}'", loc, code: ErrorCode.E_INTERNAL);
            }
        }

        private ISymbol? AddArrayCtorCall(FunctionCallExpression exp, string ctorName, ISymbol? targetSymbol, string? explicitElemText = null)
        {
            var loc = exp.SourceLocation;
            // Element type: EXPLICIT angle-bracket argument first
            // (`create_array<S>(...)` — the user named it, no inference
            // needed); then the typed assignment target when available;
            // otherwise (nested constructor as an argument) from the fill
            // argument's own type (create_array only — create_array_with's
            // function argument does not pin the element type).
            // The element's MUTABILITY rides along (F3-A): `create_array<mut T>`
            // builds a `mut array<mut T>`, and a target annotated
            // `array<mut T>` passes its element view on.
            ITypeNode? elemNode = null;
            var elemMutability = Mutability.Auto;
            if (explicitElemText != null)
            {
                // Resolve through ResolveType so the `mut ` prefix (and a
                // nested `array<mut T>` spelling) is parsed faithfully.
                var explicitElem = Model.ResolveType(explicitElemText, scope: this)
                    ?? throw new BabyPenguinException($"Cant resolve explicit element type '{explicitElemText}' of '{ctorName}'", loc, code: ErrorCode.E_RESOLVE_TYPE);
                elemNode = explicitElem.TypeNode;
                elemMutability = explicitElem.IsMutable == Mutability.Mutable ? Mutability.Mutable : Mutability.Auto;
            }
            else if (targetSymbol != null && ArrayElementOf(targetSymbol.TypeInfo) is ArrayTypeNode targetElem)
            {
                elemNode = targetElem.ElementNode;
                elemMutability = targetElem.ElementMutability;
            }
            else if (ctorName == "create_array"
                && TryResolveExpressionTypeQuiet(exp.ArgumentsExpression.Skip(1).FirstOrDefault()) is IType fillType
                && fillType.TypeNode != null)
                elemNode = fillType.TypeNode;

            if (elemNode == null)
                throw new BabyPenguinException($"'{ctorName}' requires a typed assignment target (e.g. `let a : mut i32[] = {ctorName}(...)`)", loc, code: ErrorCode.E_TYPE_INFERENCE);

            var elemText = (elemMutability == Mutability.Mutable ? "mut " : "") + elemNode.FullName();
            var to = targetSymbol ?? AllocTempSymbol(Model.GetArrayTypeNode(elemNode, elemMutability).ToType(Mutability.Mutable), loc);
            var methodName = ctorName == "create_array" ? "create" : "create_with";
            var methodSym = ResolveArrayBuiltinMethod(elemText, methodName, loc, exp);
            var args = AddCallArguments(methodSym.TypeInfo, exp.ArgumentsExpression, loc);
            // The fill argument is an ordinary argument and obeys the
            // call-boundary mutability rule (F7 removed the F3-A exemption).
            var converted = convertParamsForSymbol(methodSym, args, loc);
            AddInstruction(new FunctionCallInstruction(loc, methodSym, converted, to));
            return to;
        }

        /// <summary>Return type of an array-bound call for type sniffing
        /// (ResolveExpressionType path). Null = not array-related.</summary>
        private IType? TryGetArrayCallReturnType(FunctionCallExpression exp)
        {
            string? intrinsic = null;
            if (exp.Callee is PrimaryExpression pe && pe.IsSimple)
                intrinsic = MatchArrayIntrinsicName(pe.Text);
            else if (exp.Callee is MemberAccessExpression ma0)
                intrinsic = MatchArrayIntrinsicName(ma0.Text);
            if (intrinsic != null)
            {
                var op = intrinsic["__builtin.__array_".Length..];
                switch (op)
                {
                    case "get":
                        {
                            var elem = ArrayElementOf(TryResolveExpressionTypeQuiet(exp.ArgumentsExpression.FirstOrDefault()));
                            return elem?.ElementType;
                        }
                    case "len":
                        return Model.BasicTypeNodes.U64.ToType(Mutability.Immutable);
                    case "set" or "fill" or "copy_range":
                        return Model.BasicTypeNodes.Void.ToType(Mutability.Immutable);
                    default:
                        return null; // "new": needs a typed target, not inferable
                }
            }

            if (exp.Callee is MemberAccessExpression ma && ma.Member?.Name is "at" or "set" or "size" or "iter" or "iter_mut")
            {
                var baseType = TryResolveExpressionTypeQuiet(ma.BaseExpression!);
                var elem = ArrayElementOf(baseType);
                if (elem == null) return null;
                return ma.Member.Name switch
                {
                    // The element's READ view follows its mutability: a mutable
                    // element yields Option<mut T> / IIterator<mut T>.
                    "at" => Model.ResolveType($"__builtin.Option<{elem.ElementText}>"),
                    "set" => Model.BasicTypeNodes.Void.ToType(Mutability.Immutable),
                    "size" => Model.BasicTypeNodes.U64.ToType(Mutability.Immutable),
                    "iter" or "iter_mut" => Model.ResolveType($"__builtin.IIterator<{elem.ElementText}>")?.WithMutability(Mutability.Mutable),
                    _ => null,
                };
            }

            // create_array(_with): element type not inferable from the callee
            // alone — EXCEPT the explicit spelling `create_array<S>(...)`,
            // whose angle bracket names it (nested type sniffing and
            // argument conversion resolve the call's type without a target).
            if (exp.Callee is PrimaryExpression peCtor && peCtor.IsSimple
                && ParseArrayCtorCallee(peCtor.Text) is { } ctor && ctor.elemText != null)
            {
                var explicitElem = Model.ResolveType(ctor.elemText, scope: this);
                if (explicitElem?.TypeNode != null)
                    return Model.GetArrayTypeNode(explicitElem.TypeNode,
                        explicitElem.IsMutable == Mutability.Mutable ? Mutability.Mutable : Mutability.Auto)
                        .ToType(Mutability.Mutable);
            }
            return null;
        }

        public ISymbol AddExpression(ISyntaxExpression expression, bool isVariableInitialize, ISymbol? targetSymbol = null)
        {
            // Array binding layer intercept (must run BEFORE the generic
            // rightType sniff below — array constructors/intrinsics are not
            // type-inferable from the callee alone).
            if (expression is FunctionCallExpression arrayCall && IsArrayBoundCall(arrayCall))
            {
                var arrayResult = AddArrayCallExpression(arrayCall, isVariableInitialize, targetSymbol);
                if (arrayResult != null)
                    return arrayResult;
            }

            // Two-tier heap M2: `__builtin.__gc_promote(v)` (mirrored from
            // EmperorPenguin's core_builtin — the BP VM compiles the SAME
            // source in pass1). BabyPenguin is single-threaded with no
            // shared-side concept: evaluate the argument (no side effects in
            // the handoff shapes, but stay uniform) and emit NOTHING.
            if (expression is FunctionCallExpression gcCall && IsGcPromoteCall(gcCall))
            {
                var gcArg = gcCall.ArgumentsExpression.Select(a => AddExpression(a, false)).ToList();
                if (gcArg.Count != 1)
                    throw new BabyPenguinException("'__gc_promote' expects exactly 1 argument", gcCall.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                return gcArg[0];
            }

            ISymbol to;
            if (targetSymbol != null)
            {
                if (targetSymbol.TypeInferStatus != TypeInferStatus.ExplicitTyped)
                    throw new NotImplementedException($"Cant infer type of variable '{targetSymbol.FullName()}'");

                // A literal that does not fit the destination's range is judged
                // here, before the value is stored (the Constant case below only
                // sees the literal's own type). A negated literal (`-1`) is a
                // unary minus over a literal and is judged by its signed value.
                var literalValue = LiteralIntegerValue(expression);
                if (literalValue != null)
                    CheckIntegerLiteralFits(literalValue.Value.ToString(CultureInfo.InvariantCulture),
                        targetSymbol, expression.SourceLocation);

                var rightType = ResolveExpressionType(expression);
                // Store-site mutability (F7): a `let` / field / global initializer
                // binds the value straight into the declared slot on this path (no
                // AddAssignmentExpression), so the immut -> mut direction is judged
                // here against the SLOT's declared type. A temp slot is an internal
                // coercion register, never a user-visible typed slot.
                if (!targetSymbol.IsTemp)
                    CheckStoreMutability(targetSymbol.TypeInfo, expression, rightType, expression.SourceLocation,
                        $"slot '{targetSymbol.FullName()}'");
                if (literalValue != null && LiteralFitsTarget(expression, targetSymbol.TypeInfo))
                {
                    // An integer literal takes the destination slot's integer
                    // type by VALUE (F2i): the unannotated default is i32, but a
                    // narrower or unsigned slot still accepts a literal that
                    // fits (`let x : u8 = 5`, `let y : i8 = -5`), with the
                    // constant emitted in the destination type.
                    to = targetSymbol;
                }
                else if (rightType.FullName() == targetSymbol.TypeInfo.FullName())
                {
                    to = targetSymbol;
                }
                else if (rightType.TypeNode?.FullName() == targetSymbol.TypeNode?.FullName() && isVariableInitialize)
                {
                    // member initialization, ignore const check
                    to = targetSymbol;
                }
                else if (rightType.CanImplicitlyCastTo(targetSymbol.TypeInfo))
                {
                    to = AllocTempSymbol(ResolveExpressionType(expression), expression.SourceLocation);
                }
                else if (IntegerTypeRange(targetSymbol.TypeNode) is not null && rightType.IsIntType
                    && IsComputedExpr(expression))
                {
                    // A COMPUTED integer expression narrows into a narrower or
                    // unsigned integer slot by truncation (`let a : u8 = 2 + 2
                    // - 3;`). This is the pre-F2i semantics, kept so i32 becoming
                    // the literal default does not reject every such statement.
                    // LEAF values (a variable, a field read, a call result) and
                    // literals stay strictly checked — that is what
                    // NarrowingAssignmentRejected pins.
                    to = AllocTempSymbol(rightType, expression.SourceLocation);
                }
                else
                {
                    throw new BabyPenguinException($"Cant assign type '{rightType.FullName()}' to type '{targetSymbol.TypeInfo.FullName()}'", expression.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                }
            }
            else
            {
                to = AllocTempSymbol(ResolveExpressionType(expression), expression.SourceLocation);
            }


            ISymbol ensureType(ISymbol a, IType type, SourceLocation sourceLocation)
            {
                if (type.FullName() != a.TypeInfo.FullName())
                {
                    var temp = AllocTempSymbol(type, sourceLocation);
                    AddAssignmentExpression(new(a), temp, false, null, sourceLocation);
                    return temp;
                }
                else
                    return a;
            }

            // Lower a short-circuiting logical chain (a && b && ... or a || b || ...)
            // with control flow: evaluate operands left-to-right, assigning each
            // result into resVar, and skip the remaining operands once the result
            // is already decisive (false for &&, true for ||). Previously every
            // operand was evaluated eagerly via .Select(...).ToList(), so the
            // right-hand side always ran even when the left already fixed the
            // outcome.
            ISymbol AddShortCircuitLogical(ISyntaxExpression expression, List<ISyntaxExpression> subExpressions, bool isAnd)
            {
                var type = ResolveExpressionType(expression);
                var loc = expression.SourceLocation;
                var resVar = AllocTempSymbol(type, loc);
                var first = ensureType(AddExpression(subExpressions[0], false), type, loc);
                AddInstruction(new AssignmentInstruction(loc, first, resVar));
                // isAnd short-circuits when resVar is false (expected=false);
                // !isAnd (||) short-circuits when resVar is true (expected=true).
                var expected = !isAnd;
                for (int i = 1; i < subExpressions.Count; i++)
                {
                    var skipLabel = CreateLabel();
                    AddInstruction(new GotoInstruction(loc, skipLabel, resVar, expected));
                    var v = ensureType(AddExpression(subExpressions[i], false), type, loc);
                    AddInstruction(new AssignmentInstruction(loc, v, resVar));
                    AddInstruction(new NopInstuction(loc).WithLabel(skipLabel));
                }
                return resVar;
            }

            // convertParams now lives at the interface level (shared with the
            // array binding layer); call sites below resolve to it directly.

            switch (expression)
            {
                case TryBindExpression tb:
                    AddGeneralTryBind(tb, to, isVariableInitialize);
                    break;
                case MatchExpression m:
                    {
                        // Compile the match by rewriting it (once, memoized)
                        // into an if/try-bind/is/== chain: evaluate the
                        // scrutinee ONCE into the memoized `$m` temp symbol,
                        // register the synthesized `let` declarations, then
                        // compile the chain through the normal paths.
                        // ResolveExpressionType(m) already ran above (the
                        // `to` allocation), so EnsureRewritten is a memo hit.
                        var rewritten = MatchRewriter.EnsureRewritten(m, this);
                        var scrutSym = m.ScrutineeTempSymbol
                            ?? throw new BabyPenguinException("match rewrite is missing its scrutinee symbol", m.SourceLocation, code: ErrorCode.E_INTERNAL);
                        AddExpression(m.Scrutinee!, false, scrutSym);
                        MatchRewriter.RegisterSynthesizedDeclarations(m, this);
                        AddExpression(rewritten, isVariableInitialize, to);
                    }
                    break;
                case Expression exp:
                    {
                        AddExpression(exp.SubExpression!, isVariableInitialize, to);
                    }
                    break;
                case LogicalOrExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var resVar = AddShortCircuitLogical(exp, exp.SubExpressions, isAnd: false);
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case LogicalAndExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var resVar = AddShortCircuitLogical(exp, exp.SubExpressions, isAnd: true);
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case BitWiseOrExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var type = ResolveExpressionType(exp);
                        var tempVars = exp.SubExpressions.Select(e => AddExpression(e, false)).ToList();
                        var resVar = tempVars.Aggregate((a, b) =>
                        {
                            a = ensureType(a, type, expression.SourceLocation);
                            b = ensureType(b, type, expression.SourceLocation);
                            var res = AllocTempSymbol(type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, BinaryOperatorEnum.BitwiseOr, a, b, res));
                            return res;
                        });
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case BitwiseXorExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var type = ResolveExpressionType(exp);
                        var tempVars = exp.SubExpressions.Select(e => AddExpression(e, false)).ToList();
                        var resVar = tempVars.Aggregate((a, b) =>
                        {
                            a = ensureType(a, type, expression.SourceLocation);
                            b = ensureType(b, type, expression.SourceLocation);
                            var res = AllocTempSymbol(type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, BinaryOperatorEnum.BitwiseXor, a, b, res));
                            return res;
                        });
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case BitwiseAndExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var type = ResolveExpressionType(exp);
                        var tempVars = exp.SubExpressions.Select(e => AddExpression(e, false)).ToList();
                        var resVar = tempVars.Aggregate((a, b) =>
                        {
                            a = ensureType(a, type, expression.SourceLocation);
                            b = ensureType(b, type, expression.SourceLocation);
                            var res = AllocTempSymbol(type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, BinaryOperatorEnum.BitwiseAnd, a, b, res));
                            return res;
                        });
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case EqualityExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        if (exp.Operator != BinaryOperatorEnum.Is)
                        {
                            // Compare at the COMMON operand type (widening when
                            // one side is convertible to the other), not at the
                            // first operand's type: with the integer-literal
                            // default now i32 (F2i), `0 == i64_var` must compare
                            // at i64 instead of rejecting the pair. A pair with
                            // no convertible side keeps the first operand's type
                            // (the historical behavior for reference equality).
                            var lType = ResolveExpressionType(exp.SubExpressions[0]);
                            var rType = ResolveExpressionType(exp.SubExpressions[1]);
                            var type = lType;
                            if (lType.FullName() != rType.FullName())
                            {
                                if (lType.CanImplicitlyCastTo(rType)) type = rType;
                                else if (rType.CanImplicitlyCastTo(lType)) type = lType;
                            }
                            var a = ensureType(AddExpression(exp.SubExpressions[0], false), type, expression.SourceLocation);
                            var b = ensureType(AddExpression(exp.SubExpressions[1], false), type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, exp.Operator!.Value, a, b, to));
                        }
                        else
                        {
                            // First try to resolve as enum variant check (e.g. `x is Option.some`)
                            var leftVar = AddExpression(exp.SubExpressions[0], false);
                            var rightVar = Model.ResolveSymbol(exp.SubExpressions[1].Text, s => s.IsEnum, scope: this);
                            if (rightVar != null)
                            {
                                var enumValue = ((rightVar is MutableSymbolProxy proxy ? proxy.Symbol : rightVar) as EnumSymbol)!.Value;
                                var tempRightVar = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), exp.SourceLocation);
                                var tempLeftVar = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), exp.SourceLocation);
                                var enumValueSymbol = Model.ResolveSymbol(leftVar.TypeInfo.FullName() + "._value");
                                if (enumValueSymbol == null)
                                    throw new BabyPenguinException($"Cant resolve symbol '{leftVar.TypeInfo.FullName()}._value'", exp.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                                AddInstruction(new ReadMemberInstruction(exp.SourceLocation, enumValueSymbol, leftVar, tempLeftVar, false));
                                AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, tempRightVar, Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), enumValue.ToString()));
                                AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, BinaryOperatorEnum.Equal, tempLeftVar, tempRightVar, to));
                            }
                            else
                            {
                                // Fall back to type check (interface or class type check, e.g. `x is IShow`)
                                var checkType = Model.ResolveType(exp.SubExpressions[1].Text, scope: this);
                                if (checkType == null)
                                    throw new BabyPenguinException($"Cant resolve type '{exp.SubExpressions[1].Text}'", exp.SubExpressions[1].SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                                // Static `is I` folding (primitive interfaces round): a sealed
                                // static type (primitive incl. string — BasicTypeNode carries the
                                // `impl IHash for i64` vtables — value class, or enum) answers
                                // interface membership at compile time from the type node's vtable
                                // set; reference classes fold TRUE only (a subclass may implement
                                // more interfaces). Undecidable cases (interface-typed or generic
                                // LHS) keep the runtime TypeCheckInstruction.
                                bool? folded = null;
                                if (checkType.TypeNode is IInterfaceNode)
                                {
                                    var lhsNode = leftVar.TypeInfo?.TypeNode;
                                    if (lhsNode is not IInterfaceNode && lhsNode is IVTableContainer container)
                                    {
                                        var rhsName = checkType.TypeNode.FullName();
                                        var hit = container.ImplementedInterfaces.Any(i => i.FullName() == rhsName);
                                        var sealedKind = lhsNode is BasicTypeNode || lhsNode is IEnumNode
                                            || container.ImplementedInterfaces.Any(i => i.FullName() == "__builtin.IValueType");
                                        folded = hit ? true : sealedKind ? false : null;
                                    }
                                }
                                if (folded.HasValue)
                                    AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, to, Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), folded.Value ? "true" : "false"));
                                else
                                    AddInstruction(new TypeCheckInstruction(exp.SourceLocation, leftVar, checkType, to));
                            }
                        }
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case RelationalExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var type = ResolveExpressionType(exp);
                        // Compare at the COMMON operand type (the same pairwise
                        // promotion arithmetic uses), not at the first operand's
                        // type: with the integer-literal default now i32 (F2i),
                        // `1 < u64_var` and `i32_var < u64_var` must compare at
                        // u64 (the wider type) instead of truncating or
                        // rejecting the pair.
                        var operandType = ResolveBinaryOperationType(BinaryOperatorEnum.Add,
                            exp.SubExpressions.Select(ResolveExpressionType), expression.SourceLocation);
                        var tempVars = exp.SubExpressions.Select(e => AddExpression(e, false)).ToList();
                        var ops = exp.Operators.GetEnumerator(); ops.MoveNext();
                        var resVar = tempVars.Aggregate((a, b) =>
                        {
                            a = ensureType(a, operandType, expression.SourceLocation);
                            b = ensureType(b, operandType, expression.SourceLocation);
                            var res = AllocTempSymbol(type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, ops.Current, a, b, res));
                            ops.MoveNext();
                            return res;
                        });
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case AdditiveExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var type = ResolveExpressionType(exp);
                        var tempVars = exp.SubExpressions.Select(e => AddExpression(e, false)).ToList();
                        var ops = exp.Operators.GetEnumerator(); ops.MoveNext();
                        var resVar = tempVars.Aggregate((a, b) =>
                        {
                            a = ensureType(a, type, expression.SourceLocation);
                            b = ensureType(b, type, expression.SourceLocation);
                            var res = AllocTempSymbol(type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, ops.Current, a, b, res));
                            ops.MoveNext();
                            return res;
                        });
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case MultiplicativeExpression exp:
                    if (exp.SubExpressions.Count > 1)
                    {
                        var type = ResolveExpressionType(exp);
                        var tempVars = exp.SubExpressions.Select(e => AddExpression(e, false)).ToList();
                        var ops = exp.Operators.GetEnumerator(); ops.MoveNext();
                        var resVar = tempVars.Aggregate((a, b) =>
                        {
                            a = ensureType(a, type, expression.SourceLocation);
                            b = ensureType(b, type, expression.SourceLocation);
                            var res = AllocTempSymbol(type, expression.SourceLocation);
                            AddInstruction(new BinaryOperationInstruction(exp.SourceLocation, ops.Current, a, b, res));
                            ops.MoveNext();
                            return res;
                        });
                        AddAssignmentExpression(new(resVar), to, isVariableInitialize, null, expression.SourceLocation);
                    }
                    else
                    {
                        AddExpression(exp.SubExpressions[0], isVariableInitialize, to);
                    }
                    break;
                case CastExpression exp:
                    AddCastExpression(exp, to, exp.SourceLocation);
                    break;
                case UnaryExpression exp:
                    if (exp.HasUnaryOperator)
                    {
                        // `-<integer literal>` is judged as a literal with its
                        // SIGN (F2i): when the destination is an integer slot
                        // that holds the negated value, emit the constant
                        // "-N" directly in the destination type instead of a
                        // unary-minus instruction over a positive constant
                        // (`let x : i8 = -5`). Everything else keeps the
                        // unary-op path.
                        if (exp.UnaryOperator == UnaryOperatorEnum.Minus
                            && LiteralIntegerValue(exp) is { } negValue
                            && IntegerTypeRange(to.TypeNode) is { } negRange
                            && negValue >= negRange.min && negValue <= negRange.max)
                        {
                            AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, to, to.TypeInfo, negValue.ToString(CultureInfo.InvariantCulture)));
                        }
                        else
                        {
                            var temp_var = AddExpression(exp.SubExpression!, false);
                            AddInstruction(new UnaryOperationInstruction(exp.SourceLocation, (UnaryOperatorEnum)exp.UnaryOperator!, temp_var, to));
                        }
                    }
                    else
                    {
                        AddExpression(exp.SubExpression!, isVariableInitialize, to);
                    }
                    break;
                case PostfixExpression exp:
                    switch (exp.PostfixExpressionType)
                    {
                        case PostfixExpression.Type.FunctionCall:
                            AddExpression(exp.SubFunctionCallExpression!, isVariableInitialize, to);
                            break;
                        case PostfixExpression.Type.MemberAccess:
                            AddExpression(exp.SubMemberAccessExpression!, isVariableInitialize, to);
                            break;
                        // case PostfixExpression.Type.Slicing:
                        //     AddExpression(exp.SubSlicingExpression!, to);
                        //     break;
                        case PostfixExpression.Type.PrimaryExpression:
                            AddExpression(exp.SubPrimaryExpression!, isVariableInitialize, to);
                            break;
                        case PostfixExpression.Type.New:
                            AddExpression(exp.SubNewExpression!, isVariableInitialize, to);
                            break;
                        case PostfixExpression.Type.Wait:
                            AddExpression(exp.SubWaitExpression!, isVariableInitialize, to);
                            break;
                        case PostfixExpression.Type.SpawnAsync:
                            AddExpression(exp.SubSpawnAsyncExpression!, isVariableInitialize, to);
                            break;
                        default:
                            throw new NotImplementedException();
                    }
                    break;
                case FunctionCallExpression exp:
                    {
                        var callee = exp.Callee!;
                        // Non-literal arguments bind now (in source order); an
                        // integer literal argument is deferred until the callee
                        // type is known so it can take its parameter's integer
                        // type (F2i — a literal has no side effects, so the
                        // deferral is observationally equivalent).
                        var preBound = exp.ArgumentsExpression
                            .Select(e => IsIntegerLiteralExpr(e) ? null : AddExpression(e, false))
                            .Cast<ISymbol?>()
                            .ToList();

                        if (callee is MemberAccessExpression memberAccess)
                        {
                            // Member function call: obj.method(args) or Type.staticMethod(args)
                            var temp = AllocTempSymbol(ResolveExpressionType(memberAccess), expression.SourceLocation);
                            var funcVar = AddMemberAccessExpression(memberAccess, temp, isVariableInitialize, out _, out _);
                            CheckIterMutCall(memberAccess, funcVar, expression.SourceLocation);
                            // A method VALUE's type excludes the receiver (it is bound as the
                            // func value's owner), so argument 0 is parameter 1.
                            var paramVars = AddDeferredCallArguments(funcVar.TypeInfo, exp.ArgumentsExpression, preBound, exp.SourceLocation);
                            paramVars = convertParams(funcVar.TypeInfo, paramVars, exp.SourceLocation);
                            AddInstruction(new FunctionCallInstruction(exp.SourceLocation, funcVar, paramVars, to));
                        }
                        else if (callee is PrimaryExpression primaryExp && primaryExp.IsSimple)
                        {
                            // Simple function call: foo(args)
                            ISymbol? funVar = Model.ResolveShortSymbol(primaryExp.Text, scope: this, expressionScopeId: exp.ScopeId, excludeSymbols: InitializingExcludes, referenceLocation: primaryExp.SourceLocation);
                            if (funVar == null)
                                throw new BabyPenguinException($"Cant resolve symbol '{primaryExp.Text}'", primaryExp.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            var paramVars = AddDeferredCallArguments(funVar.TypeInfo, exp.ArgumentsExpression, preBound, exp.SourceLocation);
                            paramVars = convertParams(funVar.TypeInfo, paramVars, exp.SourceLocation);
                            if (!funVar.TypeInfo.IsFunctionType)
                                throw new BabyPenguinException($"Function call expects function symbol, but got '{funVar.TypeInfo}'", primaryExp.SourceLocation, code: ErrorCode.E_CALL_NOT_FUNCTION);
                            AddInstruction(new FunctionCallInstruction(exp.SourceLocation, funVar, paramVars, to));
                        }
                        else
                        {
                            // Other callee (e.g., result of another expression)
                            var funVar = AddExpression(callee, false);
                            if (funVar == null)
                                throw new BabyPenguinException($"Cant resolve symbol '{callee.BuildText()}'", callee.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            var paramVars = AddDeferredCallArguments(funVar.TypeInfo, exp.ArgumentsExpression, preBound, exp.SourceLocation);
                            paramVars = convertParams(funVar.TypeInfo, paramVars, exp.SourceLocation);
                            if (!funVar.TypeInfo.IsFunctionType)
                                throw new BabyPenguinException($"Function call expects function symbol, but got '{funVar.TypeInfo}'", callee.SourceLocation, code: ErrorCode.E_CALL_NOT_FUNCTION);
                            AddInstruction(new FunctionCallInstruction(exp.SourceLocation, funVar, paramVars, to));
                        }
                    }
                    break;
                case MemberAccessExpression exp:
                    {
                        AddMemberAccessExpression(exp, to, isVariableInitialize, out ISymbol? owner_var, out _);
                    }
                    break;
                case NewExpression exp:
                    {
                        AddInstruction(new NewInstanceInstruction(exp.SourceLocation, to));

                        string? enumOption = null;
                        var type = Model.ResolveType(exp.TypeSpecifier!.Name, scope: this);
                        if (type == null)
                        {
                            // if new enum, remove last dot and try again
                            var parts = NameComponents.SplitStringPreservingAngleBrackets(exp.TypeSpecifier.Name, '.');
                            if (parts.Count > 1)
                            {
                                var typeStr = parts.Take(parts.Count - 1).Aggregate((a, b) => a + "." + b);
                                var enm = Model.ResolveTypeNode(typeStr, scope: this) as IEnumNode;
                                if (enm != null)
                                {
                                    var nm = NameComponents.ParseName(exp.TypeSpecifier.Name);
                                    type = enm.ToType(nm.IsMutable);
                                }
                                enumOption = parts.Last();
                            }
                        }

                        if (type == null)
                            throw new BabyPenguinException($"Cant resolve class '{exp.TypeSpecifier.Name}'", exp.TypeSpecifier.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);

                        var typeNode = type.TypeNode;

                        if (typeNode is IClassNode cls)
                        {
                            var constructorFunc = cls.Constructor;
                            if (constructorFunc == null)
                                throw new BabyPenguinException($"Cant find constructor of type '{exp.TypeSpecifier.Name}'", exp.TypeSpecifier.SourceLocation, code: ErrorCode.E_NO_CONSTRUCTOR);
                            var constructorSymbol = constructorFunc.FunctionSymbol;
                            if (constructorSymbol == null)
                                throw new BabyPenguinException($"Cant find constructor of type '{exp.TypeSpecifier.Name}'", exp.TypeSpecifier.SourceLocation, code: ErrorCode.E_NO_CONSTRUCTOR);
                            var paramVars = new List<ISymbol> { to };
                            paramVars.AddRange(AddCallArguments(constructorSymbol.TypeInfo, exp.ArgumentsExpression, exp.SourceLocation, firstParamOffset: 2));
                            // Slot 0 is the `new` object bound to `mut this` —
                            // a receiver, not a written argument.
                            paramVars = convertParams(constructorSymbol.TypeInfo, paramVars, exp.SourceLocation, receiverCount: 1);
                            AddInstruction(new FunctionCallInstruction(exp.SourceLocation, constructorSymbol, paramVars, null));
                        }
                        else if (typeNode is IEnumNode enm)
                        {
                            var enumDecl = enm.EnumDeclarations.Find(i => i.Name == enumOption!) ??
                                throw new BabyPenguinException($"Cant find enum option '{enumOption}' in enum '{enm.FullName()}'", exp.SourceLocation, code: ErrorCode.E_ENUM_VARIANT);

                            var tempValue = AllocTempSymbol(Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), enumDecl.SourceLocation);
                            AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, tempValue, Model.BasicTypeNodes.I32.ToType(Mutability.Immutable), enumDecl.Value.ToString()));
                            AddInstruction(new WriteMemberInstruction(exp.SourceLocation, enm.ValueSymbol!, tempValue, to));
                            if (!enumDecl.TypeInfo.IsVoidType)
                            {
                                if (exp.ArgumentsExpression.Count != 1)
                                    throw new BabyPenguinException($"Enum '{enm.FullName()}.{enumDecl.Name}' expects exactly 1 argument", exp.SourceLocation, code: ErrorCode.E_ENUM_VARIANT);
                                var enmValSymbol = BindValueForSlot(exp.ArgumentsExpression[0], enumDecl.TypeInfo, false, exp.SourceLocation);
                                // An enum payload is a store site like a call
                                // boundary (F2d-b): an immutable reference
                                // argument must not be stored into an
                                // explicitly `mut` payload declaration — the
                                // enum value would carry a writable view of an
                                // object the caller holds immutably. An
                                // unmarked payload stays Auto here (pass 1
                                // resolves enum payloads with
                                // useImmutableAsDefault: false), so the view
                                // follows the enum value and is not checked.
                                CheckArgumentMutability(enmValSymbol, enumDecl.TypeInfo, exp.SourceLocation, "enum payload");
                                if (enumDecl.TypeInfo.FullName() != enmValSymbol.TypeInfo.FullName())
                                {
                                    var temp = AllocTempSymbol(enumDecl.TypeInfo, exp.SourceLocation);
                                    AddAssignmentExpression(new(enmValSymbol), temp, isVariableInitialize, sourceLocation: exp.SourceLocation);
                                    enmValSymbol = temp;
                                }
                                AddInstruction(new WriteEnumInstruction(exp.SourceLocation, enmValSymbol, to));
                            }
                            else
                            {
                                if (exp.ArgumentsExpression.Count == 1 && ResolveExpressionType(exp.ArgumentsExpression[0]).IsVoidType)
                                {
                                    // ok if pass only one void to one void
                                    var voidSymbol = AllocTempSymbol(Model.BasicTypeNodes.Void.ToType(Mutability.Immutable), exp.ArgumentsExpression[0].SourceLocation);
                                    AddInstruction(new WriteEnumInstruction(exp.SourceLocation, voidSymbol, to));
                                }
                                else if (exp.ArgumentsExpression.Count != 0)
                                {
                                    throw new BabyPenguinException($"Enum '{enm.FullName()}.{enumDecl.Name}' expects no argument", exp.SourceLocation, code: ErrorCode.E_ENUM_VARIANT);
                                }
                            }
                        }
                        else if (typeNode is IInterfaceNode intf)
                        {
                            throw new BabyPenguinException($"Cant create instance of interface '{exp.TypeSpecifier.Name}'", exp.TypeSpecifier.SourceLocation, code: ErrorCode.E_NEW_INTERFACE);
                        }
                        else throw new NotImplementedException();
                    }
                    break;
                case PrimaryExpression exp:
                    switch (exp.PrimaryExpressionType)
                    {
                        case PrimaryExpression.Type.Identifier:
                            var symbol = Model.ResolveShortSymbol(exp.Identifier!.Name,
                                s => !s.IsClassMember, scope: this, expressionScopeId: exp.ScopeId, excludeSymbols: InitializingExcludes, referenceLocation: exp.SourceLocation);
                            if (symbol == null)
                                throw new BabyPenguinException($"Cant resolve symbol '{exp.Identifier!.Name}'", exp.SourceLocation, code: ErrorCode.E_RESOLVE_SYMBOL);
                            else
                                AddAssignmentExpression(new(symbol), to, isVariableInitialize, null, expression.SourceLocation);
                            break;
                        case PrimaryExpression.Type.Constant:
                            var t = Model.BasicTypeNodes.ResolveLiteralType(exp.Literal!);
                            if (t == null) throw new BabyPenguinException($"Cant resolve Type '{exp.Literal}'", exp.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                            CheckIntegerLiteralFits(exp.Literal!, to, exp.SourceLocation);
                            AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, to, t, exp.Literal!));
                            break;
                        case PrimaryExpression.Type.StringLiteral:
                            AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, to, Model.BasicTypeNodes.String.ToType(Mutability.Immutable), exp.Literal!));
                            break;
                        case PrimaryExpression.Type.BoolLiteral:
                            AddInstruction(new AssignLiteralToSymbolInstruction(exp.SourceLocation, to, Model.BasicTypeNodes.Bool.ToType(Mutability.Immutable), exp.Literal!));
                            break;
                        case PrimaryExpression.Type.ParenthesizedExpression:
                            AddExpression(exp.ParenthesizedExpression!, isVariableInitialize, to);
                            break;
                        case PrimaryExpression.Type.CodeBlockExpression:
                            AddExpression(exp.CodeBlockExpression!, isVariableInitialize, to);
                            break;
                        case PrimaryExpression.Type.IfExpression:
                            AddExpression(exp.IfExpression!, isVariableInitialize, to);
                            break;
                        case PrimaryExpression.Type.WhileExpression:
                            AddExpression(exp.WhileExpression!, isVariableInitialize, to);
                            break;
                        case PrimaryExpression.Type.Cast:
                            AddExpression(exp.CastExpression!, isVariableInitialize, to);
                            break;
                        case PrimaryExpression.Type.MatchExpression:
                            AddExpression(exp.MatchExpression!, isVariableInitialize, to);
                            break;
                        default:
                            break;
                    }
                    break;
                case WaitExpression waitExpression:
                    {
                        if (waitExpression.Expression == null)
                        {
                            AddInstruction(new ReturnInstruction(waitExpression.SourceLocation, null, ReturnStatus.Blocked));
                        }
                        else if (waitExpression.IsChangeUnit)
                        {
                            // `wait change(x)` REMOVED (concurrency redesign M0): same
                            // no-wake-source hole as wait <condition>.
                            throw new BabyPenguinException(
                                "wait change(x) is removed: wait on an Event, a channel, a future or a port transaction instead",
                                waitExpression.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                        }
                        else if (waitExpression.Expression.GetEffectiveExpression() is MemberAccessExpression waitMa
                            && IsPortMemberAccess(waitMa, out _, out var waitPortField, out var waitPortMeta))
                        {
                            // `wait <port>` — transaction wait on the port's
                            // channel object, read RAW (a bare port read would
                            // yield the payload slot instead of the channel).
                            // Also enforces the read matrix: only the owning
                            // module may wait its input; any module may wait
                            // another's output.
                            if (waitPortMeta.IsInput
                                && !(waitMa.BaseExpression is PrimaryExpression { PrimaryExpressionType: PrimaryExpression.Type.Identifier } waitBase
                                     && waitBase.Identifier!.Name == "this"))
                                throw new BabyPenguinException($"Cannot wait on input port '{waitPortField.Name}' of another module — inputs are only visible inside their module", waitExpression.SourceLocation, code: ErrorCode.E_MUTABILITY);

                            var waitOwner = AddExpression(waitMa.BaseExpression!, false);
                            var chSym = AllocTempSymbol(waitPortField.TypeInfo, waitExpression.SourceLocation);
                            AddInstruction(new ReadMemberInstruction(waitExpression.SourceLocation, waitPortField, waitOwner, chSym, false));
                            var waitFutureTypeNode = Model.ResolveType($"__builtin.IFuture<{waitPortMeta.PayloadType.WithMutability(Mutability.Auto).FullName()}>")?.TypeNode
                                ?? throw new BabyPenguinException($"Cant resolve __builtin.IFuture<{waitPortMeta.PayloadType.WithMutability(Mutability.Auto).FullName()}>", waitExpression.SourceLocation, code: ErrorCode.E_RESOLVE_TYPE);
                            EmitFutureDoWait(chSym, waitFutureTypeNode, to, waitExpression.SourceLocation);
                        }
                        else
                        {
                            var waitExpType = ResolveExpressionType(waitExpression.Expression);
                            if (waitExpType.IsFutureType)
                            {
                                var waitExpressionSymbol = AddExpression(waitExpression.Expression, isVariableInitialize);
                                var futureType = waitExpType.TypeNode.GetImplementedInterfaceType("__builtin.IFuture<?>", waitExpression.Expression.SourceLocation) ?? throw new BabyPenguinException($"Type '{waitExpType.FullName()}' does not implement __builtin.IFuture<?> interface", waitExpression.SourceLocation, code: ErrorCode.E_ASYNC_INVALID);
                                EmitFutureDoWait(waitExpressionSymbol, futureType, to, waitExpression.SourceLocation);
                            }
                            else if (waitExpType.IsBoolType)
                            {
                                // `wait <condition>` REMOVED (concurrency redesign M0):
                                // a bool operand has no wake source — the writer of the
                                // condition cannot know who waits on it.
                                throw new BabyPenguinException(
                                    "wait <condition> is removed: wait on an Event, a channel, a future or a port transaction instead",
                                    waitExpression.SourceLocation, code: ErrorCode.E_TYPE_MISMATCH);
                            }
                            else
                            {
                                AddExpression(waitExpression.Expression, isVariableInitialize, to);
                            }
                        }
                    }
                    break;
                case SpawnAsyncExpression spawnAsyncExpression:
                    {
                        var exp = spawnAsyncExpression.Expression!;
                        //var spawnExpressionSymbol = AddExpression(exp, false);
                        // TODO: we need to convert expression into a annoymous function
                        var functionCallExpression = exp.GetEffectiveExpression() as FunctionCallExpression;
                        if (functionCallExpression == null)
                            throw new BabyPenguinException($"expecting spawn expression to be a function call", exp.SourceLocation, code: ErrorCode.E_ASYNC_INVALID);
                        var callee = functionCallExpression.Callee!.GetEffectiveExpression();
                        var funcSymbol = callee is MemberAccessExpression ma ? AddExpression(ma, false) : AddExpression((PrimaryExpression)callee!, false);
                        if (funcSymbol.TypeInfo.GenericArguments.Count > 1)
                            throw new NotImplementedException("should be rewrited to lambda expression with no arguments");
                        var type = ResolveSpawnAsyncExpressionType(spawnAsyncExpression);
                        var symbol = targetSymbol ?? AllocTempSymbol(type, spawnAsyncExpression.SourceLocation);
                        return SchedulerAddSimpleJob(funcSymbol, spawnAsyncExpression.SourceLocation, symbol);
                    }
                case CodeBlockExpression codeBlockExpression:
                    {
                        // Execute all block items as statements
                        foreach (var item in codeBlockExpression.BlockItems)
                        {
                            AddCodeBlockItem(item);
                        }
                        // Evaluate trailing expression (if present)
                        if (codeBlockExpression.TrailingExpression != null)
                        {
                            AddExpression(codeBlockExpression.TrailingExpression, isVariableInitialize, to);
                        }
                        // If no trailing expression but the last item is an if-statement with code block
                        // branches, treat it as an if-expression (grammar ambiguity resolution)
                        else if (codeBlockExpression.BlockItems.Count > 0)
                        {
                            var last = codeBlockExpression.BlockItems[^1];
                            if (last.Type == CodeBlockItem.CodeBlockItemType.Statement
                                && last.Statement?.StatementType == Statement.Type.IfStatement)
                            {
                                // Generate code for the if-statement as an if-expression
                                var ifStmt = last.Statement.IfStatement!;
                                AddIfStatementAsExpression(ifStmt, isVariableInitialize, to);
                            }
                        }
                    }
                    break;
                case IfExpression ifExpression:
                    {
                        var conditionVar = AddExpression(ifExpression.Condition!, false);
                        if (!conditionVar.TypeInfo.IsBoolType)
                            throw new BabyPenguinException($"If expression condition must be bool type, but got '{conditionVar.TypeInfo}'", ifExpression.SourceLocation, code: ErrorCode.E_COND_NOT_BOOL);

                        if (ifExpression.HasElse)
                        {
                            var elseLabel = CreateLabel();
                            var endifLabel = CreateLabel();
                            AddInstruction(new GotoInstruction(ifExpression.Condition!.SourceLocation, elseLabel, conditionVar, false));

                            // Main branch - delegate to CodeBlockExpression handler
                            AddExpression(ifExpression.MainBranch!, isVariableInitialize, to);

                            AddInstruction(new GotoInstruction(ifExpression.Condition!.SourceLocation, endifLabel));
                            AddInstruction(new NopInstuction(ifExpression.SourceLocation.EndLocation).WithLabel(elseLabel));

                            // Else branch
                            if (ifExpression.ElseBranch != null)
                            {
                                AddExpression(ifExpression.ElseBranch, isVariableInitialize, to);
                            }
                            else if (ifExpression.ElseBranchExpression != null)
                            {
                                // else if - evaluate the inner if expression
                                AddExpression(ifExpression.ElseBranchExpression, isVariableInitialize, to);
                            }

                            AddInstruction(new NopInstuction(ifExpression.SourceLocation.EndLocation).WithLabel(endifLabel));
                        }
                        else
                        {
                            // No else - execute main branch as statement
                            var endifLabel = CreateLabel();
                            AddInstruction(new GotoInstruction(ifExpression.Condition!.SourceLocation, endifLabel, conditionVar, false));
                            AddExpression(ifExpression.MainBranch!, isVariableInitialize, to);
                            AddInstruction(new NopInstuction(ifExpression.SourceLocation.EndLocation).WithLabel(endifLabel));
                        }
                    }
                    break;
                case WhileExpression whileExpression:
                    {
                        var breakValueSymbol = AllocTempSymbol(to.TypeInfo, whileExpression.SourceLocation);

                        var beginLabel = CreateLabel();
                        var endLabel = CreateLabel();
                        AddInstruction(new NopInstuction(whileExpression.Condition!.SourceLocation).WithLabel(beginLabel));
                        var conditionVar = AddExpression(whileExpression.Condition!, false);
                        if (!conditionVar.TypeInfo.IsBoolType)
                            throw new BabyPenguinException($"While expression condition must be bool type, but got '{conditionVar.TypeInfo}'", whileExpression.SourceLocation, code: ErrorCode.E_COND_NOT_BOOL);

                        var whileLoopInfo = new CurrentWhileLoopInfo(beginLabel, endLabel) { BreakValueSymbol = breakValueSymbol };
                        CodeContainerData.CurrentWhileLoop.Push(whileLoopInfo);
                        AddInstruction(new GotoInstruction(whileExpression.Condition!.SourceLocation, endLabel, conditionVar, false));

                        // Body - execute all block items (statements)
                        // Value comes from break statements instead
                        foreach (var item in whileExpression.Body!.BlockItems)
                        {
                            AddCodeBlockItem(item);
                        }

                        AddInstruction(new GotoInstruction(whileExpression.Condition!.SourceLocation, beginLabel));
                        CodeContainerData.CurrentWhileLoop.Pop();
                        AddInstruction(new NopInstuction(whileExpression.SourceLocation.EndLocation).WithLabel(endLabel));

                        AddAssignmentExpression(new(breakValueSymbol), to, false, null, whileExpression.SourceLocation);
                    }
                    break;
                default:
                    throw new NotImplementedException($"unsupported expression: {expression}");
            }

            if (targetSymbol != null && to.TypeInfo.FullName() != targetSymbol.TypeInfo.FullName())
            {
                // deal with implicity cast
                AddCastExpression(new(to), targetSymbol, expression.SourceLocation);
            }
            return to;


        }

        /// <summary>
        /// Generate code for an if-statement that should be treated as a value-returning if-expression.
        /// Used when the grammar parses an if-expression as an if-statement in code blocks.
        /// </summary>
        void AddIfStatementAsExpression(BabyPenguin.Parser.SyntaxNodes.IfStatement ifStmt, bool isVariableInitialize, ISymbol to)
        {
            var conditionVar = AddExpression(ifStmt.Condition!, false);
            if (!conditionVar.TypeInfo.IsBoolType)
                throw new BabyPenguinException($"If expression condition must be bool type, but got '{conditionVar.TypeInfo}'", ifStmt.SourceLocation, code: ErrorCode.E_COND_NOT_BOOL);

            if (ifStmt.HasElse)
            {
                var elseLabel = CreateLabel();
                var endifLabel = CreateLabel();
                AddInstruction(new GotoInstruction(ifStmt.Condition!.SourceLocation, elseLabel, conditionVar, false));

                // Main branch
                if (ifStmt.MainStatement?.StatementType == Statement.Type.SubBlock && ifStmt.MainStatement.CodeBlockExpression != null)
                    AddExpression(ifStmt.MainStatement.CodeBlockExpression, isVariableInitialize, to);

                AddInstruction(new GotoInstruction(ifStmt.Condition!.SourceLocation, endifLabel));
                AddInstruction(new NopInstuction(ifStmt.SourceLocation.EndLocation).WithLabel(elseLabel));

                // Else branch
                if (ifStmt.ElseStatement?.StatementType == Statement.Type.SubBlock && ifStmt.ElseStatement.CodeBlockExpression != null)
                {
                    AddExpression(ifStmt.ElseStatement.CodeBlockExpression, isVariableInitialize, to);
                }
                else if (ifStmt.ElseStatement?.StatementType == Statement.Type.IfStatement)
                {
                    // else-if: recursive
                    AddIfStatementAsExpression(ifStmt.ElseStatement.IfStatement!, isVariableInitialize, to);
                }

                AddInstruction(new NopInstuction(ifStmt.SourceLocation.EndLocation).WithLabel(endifLabel));
            }
            else
            {
                var endifLabel = CreateLabel();
                AddInstruction(new GotoInstruction(ifStmt.Condition!.SourceLocation, endifLabel, conditionVar, false));
                if (ifStmt.MainStatement?.StatementType == Statement.Type.SubBlock && ifStmt.MainStatement.CodeBlockExpression != null)
                    AddExpression(ifStmt.MainStatement.CodeBlockExpression, isVariableInitialize, to);
                AddInstruction(new NopInstuction(ifStmt.SourceLocation.EndLocation).WithLabel(endifLabel));
            }
        }

        public void AddInstruction(BabyPenguinIR instruction)
        {
            Instructions.Add(instruction);
        }
    }

}
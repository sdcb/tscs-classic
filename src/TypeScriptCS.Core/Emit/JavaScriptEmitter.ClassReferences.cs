using TypeScriptCS.Syntax;

namespace TypeScriptCS.Emit;

public sealed partial class JavaScriptEmitter
{
    private readonly List<ClassFieldPlan> _activeClassReferencePlans = [];

    // Provenance: pinned typescript-go internal/transformers/estransforms/
    // classfields.go: this pass still runs below ESNext even when native private
    // elements are preserved, and private instance members referencing the class
    // constructor register a class alias.
    private bool ClassFieldsTransformerRuns() =>
        !(_isTargetEsNext && _effectiveUseDefineForClassFields);

    private static bool IsPrivateInstanceMember(ClassElementSyntax member) => member switch
    {
        PropertyDeclarationSyntax property =>
            (property.Modifiers & (SyntaxModifiers.Static | SyntaxModifiers.Abstract)) == 0 &&
            (property.Modifiers & SyntaxModifiers.Accessor) == 0 &&
            IsPrivateProperty(property),
        MethodDeclarationSyntax method =>
            (method.Modifiers & (SyntaxModifiers.Static | SyntaxModifiers.Abstract)) == 0 &&
            IsPrivateName(method.Name),
        GetAccessorDeclarationSyntax getter =>
            (getter.Modifiers & (SyntaxModifiers.Static | SyntaxModifiers.Abstract)) == 0 &&
            IsPrivateName(getter.Name),
        SetAccessorDeclarationSyntax setter =>
            (setter.Modifiers & (SyntaxModifiers.Static | SyntaxModifiers.Abstract)) == 0 &&
            IsPrivateName(setter.Name),
        _ => false,
    };

    private void ConfigureClassReferenceSubstitution(
        ClassFieldPlan plan,
        SyntaxNode classNode,
        IReadOnlyList<ClassElementSyntax> members,
        string className)
    {
        var starts = CollectClassReferenceStarts(classNode, members, className);
        plan.SubstitutedClassReferenceStarts = starts;
        plan.SubstituteClassReferences = starts.Count > 0;
    }

    private bool MemberBodyContainsClassReference(ClassElementSyntax member, string className)
    {
        var collector = new ClassReferenceCollector(className, _options.PreserveConstEnums);
        return collector.MemberBodyContainsClassReference(member);
    }

    private HashSet<int> CollectClassReferenceStarts(
        SyntaxNode classNode,
        IReadOnlyList<ClassElementSyntax> members,
        string className)
    {
        var collector = new ClassReferenceCollector(className, _options.PreserveConstEnums);
        switch (classNode)
        {
            case ClassDeclarationSyntax declaration:
                collector.VisitHeritageClauses(declaration.HeritageClauses, shadowed: false);
                break;
            case ClassExpressionSyntax expression:
                collector.VisitHeritageClauses(expression.HeritageClauses, shadowed: false);
                break;
        }

        collector.VisitClassMembers(members, shadowed: false);
        return collector.Starts;
    }

    private bool TryWriteClassAliasReference(int spanStart, string identifierValue)
    {
        var tempName = GetClassAliasTempName(spanStart, identifierValue);
        if (tempName is null) return false;

        _writer.Write(tempName);
        return true;
    }

    private string? GetClassAliasTempName(int spanStart, string identifierValue)
    {
        if (_suppressClassAliasSubstitution)
        {
            return null;
        }

        if (TryGetClassAliasTempName(_currentClassPlan, spanStart, identifierValue, out var tempName))
        {
            return tempName;
        }

        for (var index = _activeClassReferencePlans.Count - 1; index >= 0; index--)
        {
            var plan = _activeClassReferencePlans[index];
            if (!ReferenceEquals(plan, _currentClassPlan) &&
                TryGetClassAliasTempName(plan, spanStart, identifierValue, out tempName))
            {
                return tempName;
            }
        }

        return null;
    }

    private static bool TryGetClassAliasTempName(
        ClassFieldPlan? plan,
        int spanStart,
        string identifierValue,
        out string? tempName)
    {
        tempName = null;
        if (plan is not
            {
                SubstituteClassReferences: true,
                ConstructorTempName: not null,
            })
        {
            return false;
        }

        if (plan.SubstitutedClassReferenceStarts is { } starts)
        {
            if (!starts.Contains(spanStart)) return false;
        }
        else if (identifierValue != plan.ClassName)
        {
            return false;
        }

        tempName = plan.ConstructorTempName;
        return true;
    }

    private void WriteClassReferenceIdentifier(IdentifierNameSyntax identifier)
    {
        var map = _sourceMap is not null && _sourceFile is not null && identifier.Span.Length > 0;
        if (map)
        {
            EnterNode(identifier);
        }

        if (!TryWriteClassAliasReference(identifier.Span.Start, identifier.Value))
        {
            _writer.WriteUtf8(identifier.Source.Slice(identifier.Span));
        }

        if (map)
        {
            ExitNode(identifier);
        }
    }

    private void WriteBindingPropertyName(NameSyntax name)
    {
        if (name is IdentifierNameSyntax identifier)
        {
            WriteClassReferenceIdentifier(identifier);
            return;
        }

        EmitBindingName(name);
    }

    // Provenance: follows pinned typescript-go classfields.go
    // memberContainsConstructorReference and visitIdentifier. Identifiers are
    // substituted only where the class binding is in scope; parameters, locals,
    // catch bindings, and nested declarations shadow it.
    private sealed class ClassReferenceCollector(string className, bool preserveConstEnums)
    {
        public HashSet<int> Starts { get; } = [];

        public bool MemberBodyContainsClassReference(ClassElementSyntax member)
        {
            switch (member)
            {
                case PropertyDeclarationSyntax { Initializer: not null } property:
                    VisitExpression(property.Initializer, shadowed: false);
                    break;
                case MethodDeclarationSyntax { Body: not null } method:
                    VisitFunctionBody(
                        method.Parameters,
                        method.Body,
                        ownName: null,
                        shadowed: false,
                        visitParameterInitializers: false);
                    break;
                case GetAccessorDeclarationSyntax { Body: not null } getter:
                    VisitFunctionBody(
                        getter.Parameters,
                        getter.Body,
                        ownName: null,
                        shadowed: false,
                        visitParameterInitializers: false);
                    break;
                case SetAccessorDeclarationSyntax { Body: not null } setter:
                    VisitFunctionBody(
                        setter.Parameters,
                        setter.Body,
                        ownName: null,
                        shadowed: false,
                        visitParameterInitializers: false);
                    break;
            }

            return Starts.Count > 0;
        }

        public void VisitClassMembers(IReadOnlyList<ClassElementSyntax> members, bool shadowed)
        {
            foreach (var member in members)
            {
                switch (member)
                {
                    case PropertyDeclarationSyntax property:
                        VisitPropertyName(property.Name, shadowed);
                        if (property.Initializer is not null) VisitExpression(property.Initializer, shadowed);
                        break;
                    case MethodDeclarationSyntax method:
                        VisitPropertyName(method.Name, shadowed);
                        VisitFunctionBody(method.Parameters, method.Body, ownName: null, shadowed, visitParameterInitializers: true);
                        break;
                    case GetAccessorDeclarationSyntax getter:
                        VisitPropertyName(getter.Name, shadowed);
                        VisitFunctionBody(getter.Parameters, getter.Body, ownName: null, shadowed, visitParameterInitializers: true);
                        break;
                    case SetAccessorDeclarationSyntax setter:
                        VisitPropertyName(setter.Name, shadowed);
                        VisitFunctionBody(setter.Parameters, setter.Body, ownName: null, shadowed, visitParameterInitializers: true);
                        break;
                    case ConstructorDeclarationSyntax constructor:
                        VisitFunctionBody(constructor.Parameters, constructor.Body, ownName: null, shadowed, visitParameterInitializers: true);
                        break;
                    case ClassStaticBlockDeclarationSyntax staticBlock:
                        // Provenance: pinned typescript-go classfields.go resolves
                        // references against the real binder scope, including
                        // function-scoped `var` declarations hoisted within a
                        // class static block.
                        var staticBlockShadowed = shadowed || StatementsDeclareVar(staticBlock.Body.Statements);
                        VisitBlock(staticBlock.Body, staticBlockShadowed);
                        break;
                }
            }
        }

        private void VisitPropertyName(NameSyntax name, bool shadowed)
        {
            switch (name)
            {
                case IdentifierNameSyntax identifier:
                    VisitIdentifierName(identifier, shadowed);
                    break;
                case ComputedPropertyNameSyntax computed:
                    VisitExpression(computed.Expression, shadowed);
                    break;
            }
        }

        private void VisitFunctionBody(
            IReadOnlyList<ParameterSyntax> parameters,
            BlockSyntax? body,
            string? ownName,
            bool shadowed,
            bool visitParameterInitializers)
        {
            var innerShadowed = shadowed ||
                (ownName is not null && ownName == className) ||
                parameters.Any(parameter => BindingContains(parameter.Name)) ||
                (body is not null && StatementsDeclareVar(body.Statements));
            if (visitParameterInitializers)
            {
                foreach (var parameter in parameters)
                {
                    VisitBindingName(parameter.Name, innerShadowed);
                    if (parameter.Initializer is not null) VisitExpression(parameter.Initializer, innerShadowed);
                }
            }

            if (body is not null) VisitBlock(body, innerShadowed);
        }

        private bool BindingContains(NameSyntax name) => name switch
        {
            IdentifierNameSyntax identifier => identifier.Value == className,
            ObjectBindingPatternSyntax pattern => pattern.Elements.Any(element => BindingContains(element.Name)),
            ArrayBindingPatternSyntax pattern => pattern.Elements.Any(element => BindingContains(element.Name)),
            _ => false,
        };

        private void VisitBindingName(NameSyntax name, bool shadowed)
        {
            switch (name)
            {
                case ObjectBindingPatternSyntax objectPattern:
                    foreach (var element in objectPattern.Elements) VisitBindingElement(element, shadowed);
                    break;
                case ArrayBindingPatternSyntax arrayPattern:
                    foreach (var element in arrayPattern.Elements) VisitBindingElement(element, shadowed);
                    break;
            }
        }

        private void VisitBindingElement(BindingElementSyntax element, bool shadowed)
        {
            if (element.PropertyName is { } propertyName) VisitBindingPropertyName(propertyName, shadowed);
            VisitBindingName(element.Name, shadowed);
            if (element.Initializer is not null) VisitExpression(element.Initializer, shadowed);
        }

        private void VisitBindingPropertyName(NameSyntax propertyName, bool shadowed)
        {
            switch (propertyName)
            {
                case IdentifierNameSyntax identifier:
                    VisitIdentifierName(identifier, shadowed);
                    break;
                case ComputedPropertyNameSyntax computed:
                    VisitExpression(computed.Expression, shadowed);
                    break;
            }
        }

        private bool StatementsDeclareVar(IReadOnlyList<StatementSyntax> statements) =>
            statements.Any(StatementDeclaresVar);

        private bool StatementDeclaresVar(StatementSyntax statement) => statement switch
        {
            VariableStatementSyntax { DeclarationList: var list } when
                list.DeclarationKind == SyntaxKind.VarKeyword &&
                list.Declarations.Any(declaration => BindingContains(declaration.Name)) => true,
            BlockSyntax block => StatementsDeclareVar(block.Statements),
            IfStatementSyntax ifStatement =>
                StatementDeclaresVar(ifStatement.ThenStatement) ||
                (ifStatement.ElseStatement is not null && StatementDeclaresVar(ifStatement.ElseStatement)),
            WhileStatementSyntax whileStatement => StatementDeclaresVar(whileStatement.Statement),
            DoStatementSyntax doStatement => StatementDeclaresVar(doStatement.Statement),
            ForStatementSyntax forStatement =>
                VariableDeclaresVar(forStatement.InitializerDeclaration) ||
                StatementDeclaresVar(forStatement.Statement),
            ForInStatementSyntax forInStatement =>
                VariableDeclaresVar(forInStatement.InitializerDeclaration) ||
                StatementDeclaresVar(forInStatement.Statement),
            ForOfStatementSyntax forOfStatement =>
                VariableDeclaresVar(forOfStatement.InitializerDeclaration) ||
                StatementDeclaresVar(forOfStatement.Statement),
            SwitchStatementSyntax switchStatement =>
                switchStatement.Clauses.Any(clause => StatementsDeclareVar(clause.Statements)),
            TryStatementSyntax tryStatement =>
                StatementsDeclareVar(tryStatement.TryBlock.Statements) ||
                (tryStatement.CatchClause is not null && StatementsDeclareVar(tryStatement.CatchClause.Block.Statements)) ||
                (tryStatement.FinallyBlock is not null && StatementsDeclareVar(tryStatement.FinallyBlock.Statements)),
            LabeledStatementSyntax labeled => StatementDeclaresVar(labeled.Statement),
            WithStatementSyntax withStatement => StatementDeclaresVar(withStatement.Statement),
            _ => false,
        };

        private bool VariableDeclaresVar(VariableDeclarationListSyntax? list) =>
            list is not null &&
            list.DeclarationKind == SyntaxKind.VarKeyword &&
            list.Declarations.Any(declaration => BindingContains(declaration.Name));

        private bool StatementsDeclareLexical(IReadOnlyList<StatementSyntax> statements)
        {
            foreach (var statement in statements)
            {
                switch (statement)
                {
                    case VariableStatementSyntax { DeclarationList: var list } when
                        list.DeclarationKind != SyntaxKind.VarKeyword &&
                        list.Declarations.Any(declaration => BindingContains(declaration.Name)):
                        return true;
                    case ClassDeclarationSyntax { Name: { Value: var name } } when name == className:
                        return true;
                    case FunctionDeclarationSyntax { Name.Value: var functionName } when functionName == className:
                        return true;
                    case EnumDeclarationSyntax { Name.Value: var enumName } when enumName == className:
                        return true;
                    case ModuleDeclarationSyntax moduleDeclaration when ModuleDeclaresName(moduleDeclaration):
                        return true;
                    case ImportDeclarationSyntax importDeclaration when ImportDeclaresName(importDeclaration):
                        return true;
                    case ImportEqualsDeclarationSyntax importEquals when
                        !importEquals.IsTypeOnly && importEquals.Name.Value == className:
                        return true;
                }
            }

            return false;
        }

        private bool ModuleDeclaresName(ModuleDeclarationSyntax declaration) =>
            declaration.Name is IdentifierNameSyntax identifier && identifier.Value == className;

        private bool ImportDeclaresName(ImportDeclarationSyntax declaration)
        {
            if (declaration.IsTypeOnly) return false;
            if (declaration.DefaultImport?.Value == className ||
                declaration.NamespaceImport?.Value == className)
            {
                return true;
            }

            return declaration.NamedImports.Any(specifier =>
                !specifier.IsTypeOnly && specifier.LocalName.Value == className);
        }

        private void VisitBlock(BlockSyntax block, bool shadowed)
        {
            VisitStatements(block.Statements, shadowed);
        }

        private void VisitStatements(IReadOnlyList<StatementSyntax> statements, bool shadowed)
        {
            var activeShadowed = shadowed || StatementsDeclareLexical(statements);
            foreach (var statement in statements)
            {
                VisitStatement(statement, activeShadowed);
            }
        }

        private void VisitStatement(StatementSyntax statement, bool shadowed)
        {
            switch (statement)
            {
                case BlockSyntax block:
                    VisitBlock(block, shadowed);
                    break;
                case ExpressionStatementSyntax expressionStatement:
                    VisitExpression(expressionStatement.Expression, shadowed);
                    break;
                case ReturnStatementSyntax { Expression: not null } returnStatement:
                    VisitExpression(returnStatement.Expression, shadowed);
                    break;
                case VariableStatementSyntax variable:
                    VisitVariableDeclarationList(variable.DeclarationList, shadowed);
                    break;
                case IfStatementSyntax ifStatement:
                    VisitExpression(ifStatement.Condition, shadowed);
                    VisitStatement(ifStatement.ThenStatement, shadowed);
                    if (ifStatement.ElseStatement is not null) VisitStatement(ifStatement.ElseStatement, shadowed);
                    break;
                case WhileStatementSyntax whileStatement:
                    VisitExpression(whileStatement.Condition, shadowed);
                    VisitStatement(whileStatement.Statement, shadowed);
                    break;
                case DoStatementSyntax doStatement:
                    VisitStatement(doStatement.Statement, shadowed);
                    VisitExpression(doStatement.Condition, shadowed);
                    break;
                case ForStatementSyntax forStatement:
                    var forShadowed = shadowed || LoopDeclarationShadows(forStatement.InitializerDeclaration);
                    if (forStatement.InitializerDeclaration is not null)
                    {
                        VisitVariableDeclarationList(forStatement.InitializerDeclaration, forShadowed);
                    }

                    if (forStatement.InitializerExpression is not null) VisitExpression(forStatement.InitializerExpression, forShadowed);
                    if (forStatement.Condition is not null) VisitExpression(forStatement.Condition, forShadowed);
                    if (forStatement.Incrementor is not null) VisitExpression(forStatement.Incrementor, forShadowed);
                    VisitStatement(forStatement.Statement, forShadowed);
                    break;
                case ForInStatementSyntax forInStatement:
                    var forInShadowed = shadowed || LoopDeclarationShadows(forInStatement.InitializerDeclaration);
                    if (forInStatement.InitializerDeclaration is not null)
                    {
                        VisitVariableDeclarationList(forInStatement.InitializerDeclaration, forInShadowed);
                    }

                    if (forInStatement.InitializerExpression is not null) VisitExpression(forInStatement.InitializerExpression, forInShadowed);
                    VisitExpression(forInStatement.Expression, forInShadowed);
                    VisitStatement(forInStatement.Statement, forInShadowed);
                    break;
                case ForOfStatementSyntax forOfStatement:
                    var forOfShadowed = shadowed || LoopDeclarationShadows(forOfStatement.InitializerDeclaration);
                    if (forOfStatement.InitializerDeclaration is not null)
                    {
                        VisitVariableDeclarationList(forOfStatement.InitializerDeclaration, forOfShadowed);
                    }

                    if (forOfStatement.InitializerExpression is not null) VisitExpression(forOfStatement.InitializerExpression, forOfShadowed);
                    VisitExpression(forOfStatement.Expression, forOfShadowed);
                    VisitStatement(forOfStatement.Statement, forOfShadowed);
                    break;
                case SwitchStatementSyntax switchStatement:
                    VisitExpression(switchStatement.Expression, shadowed);
                    var caseShadowed = shadowed ||
                        switchStatement.Clauses.Any(clause => StatementsDeclareLexical(clause.Statements));
                    foreach (var clause in switchStatement.Clauses)
                    {
                        if (clause is CaseClauseSyntax caseClause) VisitExpression(caseClause.Expression, caseShadowed);
                        foreach (var clauseStatement in clause.Statements) VisitStatement(clauseStatement, caseShadowed);
                    }

                    break;
                case TryStatementSyntax tryStatement:
                    VisitBlock(tryStatement.TryBlock, shadowed);
                    if (tryStatement.CatchClause is { } catchClause)
                    {
                        var catchName = catchClause.VariableDeclaration?.Name;
                        var catchShadowed = shadowed || (catchName is not null && BindingContains(catchName));
                        if (catchName is not null) VisitBindingName(catchName, catchShadowed);
                        VisitBlock(catchClause.Block, catchShadowed);
                    }

                    if (tryStatement.FinallyBlock is not null) VisitBlock(tryStatement.FinallyBlock, shadowed);
                    break;
                case ThrowStatementSyntax throwStatement:
                    VisitExpression(throwStatement.Expression, shadowed);
                    break;
                case LabeledStatementSyntax labeled:
                    VisitIdentifierName(labeled.Label, shadowed);
                    VisitStatement(labeled.Statement, shadowed);
                    break;
                case BreakStatementSyntax { Label: { } breakLabel }:
                    VisitIdentifierName(breakLabel, shadowed);
                    break;
                case ContinueStatementSyntax { Label: { } continueLabel }:
                    VisitIdentifierName(continueLabel, shadowed);
                    break;
                case WithStatementSyntax withStatement:
                    VisitExpression(withStatement.Expression, shadowed);
                    VisitStatement(withStatement.Statement, shadowed);
                    break;
                case FunctionDeclarationSyntax function:
                    VisitFunctionBody(function.Parameters, function.Body, function.Name.Value, shadowed, visitParameterInitializers: true);
                    break;
                case ClassDeclarationSyntax classDeclaration:
                    VisitClass(classDeclaration.Name, classDeclaration.HeritageClauses, classDeclaration.Members, shadowed);
                    break;
                case EnumDeclarationSyntax enumDeclaration:
                    VisitEnumDeclaration(enumDeclaration, shadowed);
                    break;
                case ModuleDeclarationSyntax moduleDeclaration:
                    VisitModuleDeclaration(moduleDeclaration, shadowed);
                    break;
            }
        }

        private void VisitEnumDeclaration(EnumDeclarationSyntax declaration, bool shadowed)
        {
            // Provenance: pinned typescript-go runtimesyntax.go
            // visitExpressionIdentifier qualifies bare enum-member references to
            // the enum container. A member with the outer class name therefore
            // shadows that constructor inside every emitted initializer.
            var enumShadowed = shadowed ||
                declaration.Name.Value == className ||
                declaration.Members.Any(member =>
                    GetEnumMemberName(member.Name) == className);
            if ((declaration.Modifiers & SyntaxModifiers.Declare) != 0 ||
                (!preserveConstEnums && (declaration.Modifiers & SyntaxModifiers.Const) != 0))
            {
                return;
            }

            foreach (var member in declaration.Members)
            {
                if (member.Initializer is not null) VisitExpression(member.Initializer, enumShadowed);
            }
        }

        private void VisitModuleDeclaration(ModuleDeclarationSyntax declaration, bool shadowed)
        {
            if ((declaration.Modifiers & SyntaxModifiers.Declare) != 0) return;
            var moduleShadowed = shadowed || ModuleDeclaresName(declaration);
            switch (declaration.Body)
            {
                case ModuleBlockSyntax moduleBlock:
                    VisitStatements(moduleBlock.Statements, moduleShadowed);
                    break;
                case ModuleDeclarationSyntax nestedModule:
                    VisitModuleDeclaration(nestedModule, moduleShadowed);
                    break;
            }
        }

        private bool LoopDeclarationShadows(VariableDeclarationListSyntax? list) =>
            list is not null &&
            list.DeclarationKind != SyntaxKind.VarKeyword &&
            list.Declarations.Any(declaration => BindingContains(declaration.Name));

        private void VisitVariableDeclarationList(VariableDeclarationListSyntax list, bool shadowed)
        {
            foreach (var declaration in list.Declarations)
            {
                VisitBindingName(declaration.Name, shadowed);
                if (declaration.Initializer is not null) VisitExpression(declaration.Initializer, shadowed);
            }
        }

        private void VisitClass(
            IdentifierNameSyntax? name,
            IReadOnlyList<HeritageClauseSyntax> heritageClauses,
            IReadOnlyList<ClassElementSyntax> members,
            bool shadowed)
        {
            var classShadowed = shadowed || name?.Value == className;
            VisitHeritageClauses(heritageClauses, classShadowed);
            VisitClassMembers(members, classShadowed);
        }

        public void VisitHeritageClauses(IReadOnlyList<HeritageClauseSyntax> heritageClauses, bool shadowed)
        {
            foreach (var clause in heritageClauses)
            {
                foreach (var type in clause.Types) VisitExpression(type.Expression, shadowed);
            }
        }

        private void VisitExpression(ExpressionSyntax expression, bool shadowed)
        {
            switch (expression)
            {
                case IdentifierNameSyntax identifier:
                    VisitIdentifierName(identifier, shadowed);
                    break;
                case IdentifierExpressionSyntax identifier:
                    if (!shadowed && identifier.Value == className) Starts.Add(identifier.Span.Start);
                    break;
                case PropertyAccessExpressionSyntax access:
                    VisitExpression(access.Expression, shadowed);
                    break;
                case ElementAccessExpressionSyntax element:
                    VisitExpression(element.Expression, shadowed);
                    VisitExpression(element.ArgumentExpression, shadowed);
                    break;
                case CallExpressionSyntax call:
                    VisitExpression(call.Expression, shadowed);
                    foreach (var argument in call.Arguments) VisitExpression(argument, shadowed);
                    break;
                case NewExpressionSyntax newExpression:
                    VisitExpression(newExpression.Expression, shadowed);
                    foreach (var argument in newExpression.Arguments) VisitExpression(argument, shadowed);
                    break;
                case BinaryExpressionSyntax binary:
                    VisitExpression(binary.Left, shadowed);
                    VisitExpression(binary.Right, shadowed);
                    break;
                case AssignmentExpressionSyntax assignment:
                    VisitExpression(assignment.Left, shadowed);
                    VisitExpression(assignment.Right, shadowed);
                    break;
                case ConditionalExpressionSyntax conditional:
                    VisitExpression(conditional.Condition, shadowed);
                    VisitExpression(conditional.WhenTrue, shadowed);
                    VisitExpression(conditional.WhenFalse, shadowed);
                    break;
                case ParenthesizedExpressionSyntax parenthesized:
                    VisitExpression(parenthesized.Expression, shadowed);
                    break;
                case PrefixUnaryExpressionSyntax prefix:
                    VisitExpression(prefix.Operand, shadowed);
                    break;
                case PostfixUnaryExpressionSyntax postfix:
                    VisitExpression(postfix.Operand, shadowed);
                    break;
                case ArrayLiteralExpressionSyntax array:
                    foreach (var element in array.Elements) VisitExpression(element, shadowed);
                    break;
                case ObjectLiteralExpressionSyntax objectLiteral:
                    foreach (var property in objectLiteral.Properties)
                    {
                        switch (property)
                        {
                            case PropertyAssignmentSyntax assignment:
                                VisitPropertyName(assignment.Name, shadowed);
                                VisitExpression(assignment.Initializer, shadowed);
                                break;
                            case ShorthandPropertyAssignmentSyntax shorthand:
                                if (!shadowed && shorthand.Name.Value == className)
                                {
                                    Starts.Add(shorthand.Name.Span.Start);
                                }

                                if (shorthand.Initializer is not null)
                                {
                                    VisitExpression(shorthand.Initializer, shadowed);
                                }

                                break;
                            case SpreadAssignmentSyntax spread:
                                VisitExpression(spread.Expression, shadowed);
                                break;
                            case MethodDeclarationSyntax method:
                                VisitPropertyName(method.Name, shadowed);
                                VisitFunctionBody(method.Parameters, method.Body, ownName: null, shadowed, visitParameterInitializers: true);
                                break;
                            case GetAccessorDeclarationSyntax getter:
                                VisitPropertyName(getter.Name, shadowed);
                                VisitFunctionBody(getter.Parameters, getter.Body, ownName: null, shadowed, visitParameterInitializers: true);
                                break;
                            case SetAccessorDeclarationSyntax setter:
                                VisitPropertyName(setter.Name, shadowed);
                                VisitFunctionBody(setter.Parameters, setter.Body, ownName: null, shadowed, visitParameterInitializers: true);
                                break;
                        }
                    }

                    break;
                case SpreadElementSyntax spread:
                    VisitExpression(spread.Expression, shadowed);
                    break;
                case AsExpressionSyntax asExpression:
                    VisitExpression(asExpression.Expression, shadowed);
                    break;
                case TypeAssertionExpressionSyntax typeAssertion:
                    VisitExpression(typeAssertion.Expression, shadowed);
                    break;
                case NonNullExpressionSyntax nonNull:
                    VisitExpression(nonNull.Expression, shadowed);
                    break;
                case InstantiationExpressionSyntax instantiation:
                    VisitExpression(instantiation.Expression, shadowed);
                    break;
                case ArrowFunctionSyntax arrow:
                    VisitArrowFunction(arrow, shadowed);
                    break;
                case FunctionExpressionSyntax functionExpression:
                    VisitFunctionBody(
                        functionExpression.Declaration.Parameters,
                        functionExpression.Declaration.Body,
                        functionExpression.Declaration.Name is { } functionName ? functionName.Value : null,
                        shadowed,
                        visitParameterInitializers: true);
                    break;
                case TemplateExpressionSyntax template:
                    foreach (var span in template.Spans) VisitExpression(span.Expression, shadowed);
                    break;
                case TaggedTemplateExpressionSyntax tagged:
                    VisitExpression(tagged.Tag, shadowed);
                    VisitExpression(tagged.Template, shadowed);
                    break;
                case ClassExpressionSyntax classExpression:
                    VisitClass(classExpression.Name, classExpression.HeritageClauses, classExpression.Members, shadowed);
                    break;
                case YieldExpressionSyntax { Expression: not null } yield:
                    VisitExpression(yield.Expression, shadowed);
                    break;
                case JsxElementSyntax jsx:
                    VisitJsxExpression(jsx.OpeningElement.TagName, shadowed);
                    VisitJsxAttributes(jsx.OpeningElement.Attributes, shadowed);
                    VisitJsxExpression(jsx.ClosingElement.TagName, shadowed);
                    foreach (var child in jsx.Children) VisitExpression(child, shadowed);
                    break;
                case JsxSelfClosingElementSyntax jsx:
                    VisitJsxExpression(jsx.TagName, shadowed);
                    VisitJsxAttributes(jsx.Attributes, shadowed);
                    break;
                case JsxFragmentSyntax jsx:
                    foreach (var child in jsx.Children) VisitExpression(child, shadowed);
                    break;
                case JsxExpressionSyntax { Expression: not null } jsxExpression:
                    VisitExpression(jsxExpression.Expression, shadowed);
                    break;
            }
        }

        private void VisitArrowFunction(ArrowFunctionSyntax arrow, bool shadowed)
        {
            if (arrow.Body is BlockSyntax block)
            {
                VisitFunctionBody(arrow.Parameters, block, ownName: null, shadowed, visitParameterInitializers: true);
                return;
            }

            var innerShadowed = shadowed || arrow.Parameters.Any(parameter => BindingContains(parameter.Name));
            foreach (var parameter in arrow.Parameters)
            {
                VisitBindingName(parameter.Name, innerShadowed);
                if (parameter.Initializer is not null) VisitExpression(parameter.Initializer, innerShadowed);
            }

            VisitExpression((ExpressionSyntax)arrow.Body, innerShadowed);
        }

        private void VisitJsxAttributes(JsxAttributesSyntax attributes, bool shadowed)
        {
            foreach (var attribute in attributes.Properties)
            {
                switch (attribute)
                {
                    case JsxAttributeSyntax jsxAttribute:
                        if (jsxAttribute.Name is IdentifierNameSyntax attributeName)
                        {
                            VisitIdentifierName(attributeName, shadowed);
                        }

                        if (jsxAttribute.Initializer is not null)
                        {
                            VisitExpression(jsxAttribute.Initializer, shadowed);
                        }

                        break;
                    case JsxSpreadAttributeSyntax spread:
                        VisitExpression(spread.Expression, shadowed);
                        break;
                }
            }
        }

        private void VisitJsxExpression(ExpressionSyntax tagName, bool shadowed)
        {
            var value = tagName switch
            {
                IdentifierExpressionSyntax identifier => identifier.Value,
                IdentifierNameSyntax identifier => identifier.Value,
                _ => null,
            };
            if (value is { Length: > 0 } && char.IsLower(value[0]))
            {
                return;
            }

            VisitExpression(tagName, shadowed);
        }

        private void VisitIdentifierName(IdentifierNameSyntax identifier, bool shadowed)
        {
            if (!shadowed && identifier.Value == className) Starts.Add(identifier.Span.Start);
        }
    }
}

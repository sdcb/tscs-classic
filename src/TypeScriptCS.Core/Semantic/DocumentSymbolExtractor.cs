using System.Globalization;
using System.Text;
using TypeScriptCS.Session;
using TypeScriptCS.StringUtil;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Extracts an immutable document outline from one parsed source file. The traversal follows
/// the pinned typescript-go internal/ls/symbols.go document-symbol visitor: declaration nodes
/// form the outline while nested declarations inside bodies and initializers become children.
/// </summary>
internal static class DocumentSymbolExtractor
{
    private const int MaxSymbolNameLength = 150;

    internal static DocumentSymbolItem[] Extract(
        SourceFileSyntax syntax,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        var walker = new Walker(syntax.Source, cancellationToken);
        return walker.Extract(syntax);
    }

    private readonly record struct ExpressionContext(
        string? DefaultLabel,
        string? AssignedName,
        string? CallLabel)
    {
        public static ExpressionContext None => default;

        public static ExpressionContext ForCallArgument(string? callLabel) =>
            new(null, null, callLabel);

        public static ExpressionContext ForAssigned(string? assignedName) =>
            new(null, assignedName, null);

        public static ExpressionContext ForDefaultExport(string label) =>
            new(label, null, null);
    }

    private sealed class Walker(SourceText source, CancellationToken cancellationToken)
    {
        internal DocumentSymbolItem[] Extract(SourceFileSyntax syntax)
        {
            CheckCancellation();
            var symbols = new List<DocumentSymbolItem>();
            VisitStatements(syntax.Statements, symbols);
            return MergeSymbols(symbols);
        }

        private void CheckCancellation() => cancellationToken.ThrowIfCancellationRequested();

        private DocumentSymbolItem[] CollectStatements(IReadOnlyList<StatementSyntax> statements)
        {
            var symbols = new List<DocumentSymbolItem>();
            VisitStatements(statements, symbols);
            return MergeSymbols(symbols);
        }

        private DocumentSymbolItem[] CollectBlock(BlockSyntax? block)
        {
            if (block is null)
            {
                return [];
            }

            return CollectStatements(block.Statements);
        }

        private DocumentSymbolItem[] CollectExpression(
            ExpressionSyntax? expression,
            ExpressionContext context = default)
        {
            var symbols = new List<DocumentSymbolItem>();
            VisitExpression(expression, symbols, context);
            return MergeSymbols(symbols);
        }

        private DocumentSymbolItem[] CollectChildrenOf(
            SyntaxNode? node,
            ExpressionContext context = default)
        {
            if (node is null)
            {
                return [];
            }

            var symbols = new List<DocumentSymbolItem>();
            VisitChildrenOf(node, symbols, context);
            return MergeSymbols(symbols);
        }

        private void VisitChildrenOf(
            SyntaxNode node,
            List<DocumentSymbolItem> output,
            ExpressionContext context = default)
        {
            CheckCancellation();
            switch (node)
            {
                case BlockSyntax block:
                    VisitStatements(block.Statements, output);
                    break;

                case ExpressionSyntax expression:
                    VisitExpressionChildren(expression, output, context);
                    break;
            }
        }

        private void VisitStatements(
            IReadOnlyList<StatementSyntax> statements,
            List<DocumentSymbolItem> output)
        {
            foreach (var statement in statements)
            {
                CheckCancellation();
                VisitStatement(statement, output);
            }
        }

        private void VisitStatement(StatementSyntax statement, List<DocumentSymbolItem> output)
        {
            CheckCancellation();
            switch (statement)
            {
                case BlockSyntax block:
                    VisitStatements(block.Statements, output);
                    break;

                case VariableStatementSyntax variableStatement:
                    VisitVariableDeclarationList(variableStatement.DeclarationList, output);
                    break;

                case FunctionDeclarationSyntax function:
                    VisitFunctionDeclaration(function, output);
                    break;

                case ClassDeclarationSyntax @class:
                    AddClassSymbol(
                        @class.Name,
                        @class.Modifiers,
                        @class.Span,
                        @class.HeritageClauses,
                        @class.Members,
                        ExpressionContext.None,
                        output);
                    break;

                case InterfaceDeclarationSyntax @interface:
                    VisitInterfaceDeclaration(@interface, output);
                    break;

                case TypeAliasDeclarationSyntax typeAlias:
                    AddNamedSymbol(
                        typeAlias.Name,
                        DocumentSymbolKind.Class,
                        typeAlias.Span,
                        [],
                        output);
                    break;

                case EnumDeclarationSyntax @enum:
                    VisitEnumDeclaration(@enum, output);
                    break;

                case ModuleDeclarationSyntax module:
                    VisitModuleDeclaration(module, output);
                    break;

                case ImportDeclarationSyntax import:
                    VisitImportDeclaration(import, output);
                    break;

                case ImportEqualsDeclarationSyntax importEquals:
                    AddNamedSymbol(
                        importEquals.Name,
                        DocumentSymbolKind.Variable,
                        importEquals.Span,
                        [],
                        output);
                    break;

                case ExportDeclarationSyntax exportDeclaration:
                    foreach (var specifier in exportDeclaration.NamedExports)
                    {
                        AddNamedSymbol(
                            specifier.ExportedName,
                            DocumentSymbolKind.Variable,
                            specifier.Span,
                            [],
                            output);
                    }

                    break;

                case ExportAssignmentSyntax exportAssignment:
                    VisitExportAssignment(exportAssignment, output);
                    break;

                case ExpressionStatementSyntax expressionStatement:
                    VisitExpression(expressionStatement.Expression, output, ExpressionContext.None);
                    break;

                case ReturnStatementSyntax returnStatement:
                    VisitExpression(returnStatement.Expression, output, ExpressionContext.None);
                    break;

                case ThrowStatementSyntax throwStatement:
                    VisitExpression(throwStatement.Expression, output, ExpressionContext.None);
                    break;

                case IfStatementSyntax ifStatement:
                    VisitExpression(ifStatement.Condition, output, ExpressionContext.None);
                    VisitStatement(ifStatement.ThenStatement, output);
                    if (ifStatement.ElseStatement is not null)
                    {
                        VisitStatement(ifStatement.ElseStatement, output);
                    }

                    break;

                case WhileStatementSyntax whileStatement:
                    VisitExpression(whileStatement.Condition, output, ExpressionContext.None);
                    VisitStatement(whileStatement.Statement, output);
                    break;

                case ForStatementSyntax forStatement:
                    if (forStatement.InitializerDeclaration is not null)
                    {
                        VisitVariableDeclarationList(forStatement.InitializerDeclaration, output);
                    }

                    VisitExpression(forStatement.InitializerExpression, output, ExpressionContext.None);
                    VisitExpression(forStatement.Condition, output, ExpressionContext.None);
                    VisitExpression(forStatement.Incrementor, output, ExpressionContext.None);
                    VisitStatement(forStatement.Statement, output);
                    break;

                case ForInStatementSyntax forInStatement:
                    VisitForInOrOf(
                        forInStatement.InitializerDeclaration,
                        forInStatement.InitializerExpression,
                        forInStatement.Expression,
                        forInStatement.Statement,
                        output);
                    break;

                case ForOfStatementSyntax forOfStatement:
                    VisitForInOrOf(
                        forOfStatement.InitializerDeclaration,
                        forOfStatement.InitializerExpression,
                        forOfStatement.Expression,
                        forOfStatement.Statement,
                        output);
                    break;

                case DoStatementSyntax doStatement:
                    VisitStatement(doStatement.Statement, output);
                    VisitExpression(doStatement.Condition, output, ExpressionContext.None);
                    break;

                case LabeledStatementSyntax labeledStatement:
                    VisitStatement(labeledStatement.Statement, output);
                    break;

                case WithStatementSyntax withStatement:
                    VisitExpression(withStatement.Expression, output, ExpressionContext.None);
                    VisitStatement(withStatement.Statement, output);
                    break;

                case SwitchStatementSyntax switchStatement:
                    VisitExpression(switchStatement.Expression, output, ExpressionContext.None);
                    foreach (var clause in switchStatement.Clauses)
                    {
                        if (clause is CaseClauseSyntax caseClause)
                        {
                            VisitExpression(caseClause.Expression, output, ExpressionContext.None);
                        }

                        VisitStatements(clause.Statements, output);
                    }

                    break;

                case TryStatementSyntax tryStatement:
                    VisitStatements(tryStatement.TryBlock.Statements, output);
                    if (tryStatement.CatchClause is { } catchClause)
                    {
                        if (catchClause.VariableDeclaration is not null)
                        {
                            VisitVariableDeclaration(catchClause.VariableDeclaration, output);
                        }

                        VisitStatements(catchClause.Block.Statements, output);
                    }

                    if (tryStatement.FinallyBlock is not null)
                    {
                        VisitStatements(tryStatement.FinallyBlock.Statements, output);
                    }

                    break;
            }
        }

        private void VisitForInOrOf(
            VariableDeclarationListSyntax? initializerDeclaration,
            ExpressionSyntax? initializerExpression,
            ExpressionSyntax expression,
            StatementSyntax statement,
            List<DocumentSymbolItem> output)
        {
            if (initializerDeclaration is not null)
            {
                VisitVariableDeclarationList(initializerDeclaration, output);
            }

            VisitExpression(initializerExpression, output, ExpressionContext.None);
            VisitExpression(expression, output, ExpressionContext.None);
            VisitStatement(statement, output);
        }

        private void VisitVariableDeclarationList(
            VariableDeclarationListSyntax declarationList,
            List<DocumentSymbolItem> output)
        {
            foreach (var declaration in declarationList.Declarations)
            {
                CheckCancellation();
                VisitVariableDeclaration(declaration, output);
            }
        }

        private void VisitVariableDeclaration(
            VariableDeclarationSyntax declaration,
            List<DocumentSymbolItem> output)
        {
            if (declaration.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax)
            {
                VisitBindingName(declaration.Name, output);
                return;
            }

            var name = GetNameText(declaration.Name);
            if (name.Length == 0)
            {
                return;
            }

            var children = CollectChildrenOf(declaration.Initializer);
            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Variable,
                GetDeclarationRangeSpan(declaration.Span, declaration.Initializer),
                declaration.Name.Span,
                children);
        }

        private void VisitBindingName(NameSyntax name, List<DocumentSymbolItem> output)
        {
            switch (name)
            {
                case ObjectBindingPatternSyntax objectPattern:
                    foreach (var element in objectPattern.Elements)
                    {
                        VisitBindingElement(element, output);
                    }

                    break;

                case ArrayBindingPatternSyntax arrayPattern:
                    foreach (var element in arrayPattern.Elements)
                    {
                        VisitBindingElement(element, output);
                    }

                    break;
            }
        }

        private void VisitBindingElement(BindingElementSyntax element, List<DocumentSymbolItem> output)
        {
            CheckCancellation();
            if (IsElidedBindingElement(element))
            {
                return;
            }

            if (element.Name is ObjectBindingPatternSyntax or ArrayBindingPatternSyntax)
            {
                VisitBindingName(element.Name, output);
                return;
            }

            var name = GetNameText(element.Name);
            if (name.Length == 0)
            {
                return;
            }

            var children = CollectChildrenOf(element.Initializer);
            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Variable,
                GetDeclarationRangeSpan(element.Span, element.Initializer),
                element.Name.Span,
                children);
        }

        private bool IsElidedBindingElement(BindingElementSyntax element) =>
            element.Initializer is null &&
            element.Name.Span.Length == 1 &&
            element.Name.Span.Start >= 0 &&
            element.Name.Span.End <= source.Length &&
            source[element.Name.Span.Start] == (byte)',';

        private TextSpan GetDeclarationRangeSpan(
            TextSpan declarationSpan,
            ExpressionSyntax? initializer)
        {
            if (initializer is null)
            {
                return declarationSpan;
            }

            var end = Math.Max(declarationSpan.End, initializer.Span.End);
            if (initializer.Span.Length == 0 &&
                initializer.Span.Start >= declarationSpan.End &&
                initializer.Span.Start < source.Length &&
                source[initializer.Span.Start] is (byte)'(' or (byte)'[' or (byte)'{')
            {
                end = Math.Max(end, initializer.Span.Start + 1);
            }

            return end <= declarationSpan.End
                ? declarationSpan
                : new TextSpan(declarationSpan.Start, end - declarationSpan.Start);
        }

        private void VisitFunctionDeclaration(
            FunctionDeclarationSyntax function,
            List<DocumentSymbolItem> output)
        {
            var name = GetNameText(function.Name);
            DocumentSymbolItem[] children;
            if (name.Length > 0)
            {
                children = CollectBlock(function.Body);
                AddSymbol(
                    output,
                    name,
                    DocumentSymbolKind.Function,
                    function.Span,
                    function.Name.Span,
                    children);
                return;
            }

            var label = (function.Modifiers & SyntaxModifiers.Default) != 0 ? "default" : "<function>";
            children = CollectBlock(function.Body);
            AddSymbol(
                output,
                label,
                DocumentSymbolKind.Function,
                function.Span,
                selectionSpan: null,
                children);
        }

        private void VisitInterfaceDeclaration(
            InterfaceDeclarationSyntax @interface,
            List<DocumentSymbolItem> output)
        {
            var name = GetNameText(@interface.Name);
            if (name.Length == 0)
            {
                return;
            }

            var children = new List<DocumentSymbolItem>();
            foreach (var member in @interface.Members)
            {
                CheckCancellation();
                VisitTypeElement(member, children);
            }

            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Interface,
                @interface.Span,
                @interface.Name.Span,
                MergeSymbols(children));
        }

        private void VisitEnumDeclaration(
            EnumDeclarationSyntax @enum,
            List<DocumentSymbolItem> output)
        {
            var name = GetNameText(@enum.Name);
            if (name.Length == 0)
            {
                return;
            }

            var children = new List<DocumentSymbolItem>();
            foreach (var member in @enum.Members)
            {
                CheckCancellation();
                var memberName = GetNameText(member.Name);
                if (memberName.Length == 0)
                {
                    continue;
                }

                AddSymbol(
                    children,
                    memberName,
                    DocumentSymbolKind.EnumMember,
                    member.Span,
                    member.Name.Span,
                    []);
            }

            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Enum,
                @enum.Span,
                @enum.Name.Span,
                MergeSymbols(children));
        }

        private void VisitModuleDeclaration(
            ModuleDeclarationSyntax module,
            List<DocumentSymbolItem> output)
        {
            var names = new List<string>();
            var selectionStart = module.Name.Span.Start;
            var selectionEnd = module.Name.Span.End;
            var interior = module;
            while (true)
            {
                CheckCancellation();
                var part = GetNodeNameText(interior.Name);
                if (part.Length > 0)
                {
                    names.Add(part);
                }

                selectionEnd = interior.Name.Span.End;
                if (interior.Body is ModuleDeclarationSyntax nested)
                {
                    interior = nested;
                    continue;
                }

                break;
            }

            var name = string.Join(".", names);
            if (name.Length == 0)
            {
                return;
            }

            var children = interior.Body is ModuleBlockSyntax block
                ? CollectStatements(block.Statements)
                : [];
            var selectionLength = Math.Max(0, selectionEnd - selectionStart);
            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Namespace,
                module.Span,
                new TextSpan(selectionStart, selectionLength),
                children);
        }

        private void VisitImportDeclaration(
            ImportDeclarationSyntax import,
            List<DocumentSymbolItem> output)
        {
            if (import.DefaultImport is { } defaultImport)
            {
                AddNameNodeSymbol(defaultImport, DocumentSymbolKind.Variable, output);
            }

            if (import.NamespaceImport is { } namespaceImport)
            {
                var namespaceName = GetNameText(namespaceImport);
                if (namespaceName.Length > 0)
                {
                    AddSymbol(
                        output,
                        namespaceName,
                        DocumentSymbolKind.Variable,
                        GetNamespaceImportRangeSpan(import.Span, namespaceImport.Span),
                        namespaceImport.Span,
                        []);
                }
            }

            foreach (var specifier in import.NamedImports)
            {
                CheckCancellation();
                var name = GetNameText(specifier.LocalName);
                if (name.Length == 0)
                {
                    continue;
                }

                AddSymbol(
                    output,
                    name,
                    DocumentSymbolKind.Variable,
                    specifier.Span,
                    specifier.LocalName.Span,
                    []);
            }
        }

        private void AddNameNodeSymbol(
            IdentifierNameSyntax nameNode,
            DocumentSymbolKind kind,
            List<DocumentSymbolItem> output)
        {
            var name = GetNameText(nameNode);
            if (name.Length == 0)
            {
                return;
            }

            AddSymbol(output, name, kind, nameNode.Span, nameNode.Span, []);
        }

        private TextSpan GetNamespaceImportRangeSpan(TextSpan importSpan, TextSpan nameSpan)
        {
            var start = nameSpan.Start;
            for (var probe = nameSpan.Start - 1; probe >= importSpan.Start; probe--)
            {
                if (source[probe] == (byte)'*')
                {
                    start = probe;
                    break;
                }
            }

            return new TextSpan(start, nameSpan.End - start);
        }

        private void VisitExportAssignment(
            ExportAssignmentSyntax exportAssignment,
            List<DocumentSymbolItem> output)
        {
            if (exportAssignment.IsExportEquals)
            {
                var children = CollectExpression(
                    exportAssignment.Expression,
                    ExpressionContext.ForDefaultExport("export="));
                AddSymbol(
                    output,
                    "export=",
                    DocumentSymbolKind.Variable,
                    exportAssignment.Span,
                    selectionSpan: null,
                    children);
                return;
            }

            VisitExpression(
                exportAssignment.Expression,
                output,
                ExpressionContext.ForDefaultExport("default"));
        }

        private void VisitTypeElement(TypeElementSyntax element, List<DocumentSymbolItem> output)
        {
            switch (element)
            {
                case PropertySignatureSyntax property:
                    AddNamedSymbol(property.Name, DocumentSymbolKind.Property, GetTypeElementRangeSpan(property.Span), [], output);
                    break;

                case MethodSignatureSyntax method:
                    AddNamedSymbol(method.Name, DocumentSymbolKind.Method, GetTypeElementRangeSpan(method.Span), [], output);
                    break;

                case CallSignatureSyntax call:
                    AddSymbol(
                        output,
                        "()",
                        DocumentSymbolKind.Method,
                        GetTypeElementRangeSpan(call.Span),
                        selectionSpan: null,
                        []);
                    break;

                case ConstructSignatureSyntax construct:
                    AddSymbol(
                        output,
                        "new()",
                        DocumentSymbolKind.Constructor,
                        GetTypeElementRangeSpan(construct.Span),
                        selectionSpan: null,
                        []);
                    break;

                case IndexSignatureSyntax index:
                    AddSymbol(
                        output,
                        "[]",
                        DocumentSymbolKind.Property,
                        GetTypeElementRangeSpan(index.Span),
                        selectionSpan: null,
                        []);
                    break;
            }
        }

        private TextSpan GetTypeElementRangeSpan(TextSpan span)
        {
            var end = Math.Clamp(span.End, span.Start, source.Length);
            var probe = end;
            while (probe < source.Length &&
                   source[probe] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                probe++;
            }

            return probe < source.Length && source[probe] is (byte)';' or (byte)','
                ? new TextSpan(span.Start, probe + 1 - span.Start)
                : span;
        }

        private void VisitClassElement(ClassElementSyntax element, List<DocumentSymbolItem> output)
        {
            CheckCancellation();
            switch (element)
            {
                case ConstructorDeclarationSyntax constructor:
                    AddSymbol(
                        output,
                        "constructor",
                        DocumentSymbolKind.Constructor,
                        constructor.Span,
                        selectionSpan: null,
                        CollectBlock(constructor.Body));
                    foreach (var parameter in constructor.Parameters)
                    {
                        if (!IsParameterProperty(parameter))
                        {
                            continue;
                        }

                        AddNamedSymbol(
                            parameter.Name,
                            DocumentSymbolKind.Property,
                            parameter.Span,
                            [],
                            output,
                            parameter.Name.Span);
                    }

                    break;

                case MethodDeclarationSyntax method:
                    AddNamedSymbol(
                        method.Name,
                        DocumentSymbolKind.Method,
                        method.Span,
                        CollectBlock(method.Body),
                        output);
                    break;

                case GetAccessorDeclarationSyntax getter:
                    AddNamedSymbol(
                        getter.Name,
                        DocumentSymbolKind.Property,
                        getter.Span,
                        CollectBlock(getter.Body),
                        output);
                    break;

                case SetAccessorDeclarationSyntax setter:
                    AddNamedSymbol(
                        setter.Name,
                        DocumentSymbolKind.Property,
                        setter.Span,
                        CollectBlock(setter.Body),
                        output);
                    break;

                case PropertyDeclarationSyntax property:
                    AddNamedSymbol(
                        property.Name,
                        DocumentSymbolKind.Property,
                        GetDeclarationRangeSpan(property.Span, property.Initializer),
                        CollectChildrenOf(property.Initializer),
                        output);
                    break;

                case ClassIndexSignatureSyntax index:
                    AddSymbol(
                        output,
                        "[]",
                        DocumentSymbolKind.Property,
                        GetTypeElementRangeSpan(index.Span),
                        selectionSpan: null,
                        []);
                    break;

                case ClassStaticBlockDeclarationSyntax staticBlock:
                    VisitStatements(staticBlock.Body.Statements, output);
                    break;
            }
        }

        private bool IsParameterProperty(ParameterSyntax parameter) =>
            (parameter.Modifiers &
                (SyntaxModifiers.Public |
                 SyntaxModifiers.Private |
                 SyntaxModifiers.Protected |
                 SyntaxModifiers.Readonly |
                 SyntaxModifiers.Override)) != 0;

        private void AddClassSymbol(
            IdentifierNameSyntax? nameNode,
            SyntaxModifiers modifiers,
            TextSpan rangeSpan,
            IReadOnlyList<HeritageClauseSyntax> heritageClauses,
            IReadOnlyList<ClassElementSyntax> members,
            ExpressionContext context,
            List<DocumentSymbolItem> output)
        {
            CheckCancellation();
            var name = nameNode is null ? string.Empty : GetNameText(nameNode);
            TextSpan? selectionSpan = null;
            if (name.Length > 0)
            {
                selectionSpan = nameNode!.Span;
            }
            else if (context.AssignedName is { Length: > 0 } assigned)
            {
                name = assigned;
            }
            else if (context.DefaultLabel is { Length: > 0 } defaultLabel)
            {
                name = defaultLabel;
            }
            else
            {
                name = (modifiers & SyntaxModifiers.Default) != 0 ? "default" : "<class>";
            }

            if (name.Length == 0)
            {
                return;
            }

            var children = new List<DocumentSymbolItem>();
            VisitHeritageExpressions(heritageClauses, children);
            foreach (var member in members)
            {
                VisitClassElement(member, children);
            }

            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Class,
                rangeSpan,
                selectionSpan,
                MergeSymbols(children));
        }

        private void VisitExpression(
            ExpressionSyntax? expression,
            List<DocumentSymbolItem> output,
            ExpressionContext context)
        {
            if (expression is null)
            {
                return;
            }

            CheckCancellation();
            switch (expression)
            {
                case FunctionExpressionSyntax function:
                    VisitFunctionExpression(function, output, context);
                    break;

                case ArrowFunctionSyntax arrow:
                    VisitArrowFunction(arrow, output, context);
                    break;

                case ClassExpressionSyntax @class:
                    AddClassSymbol(
                        @class.Name,
                        @class.Modifiers,
                        @class.Span,
                        @class.HeritageClauses,
                        @class.Members,
                        context,
                        output);
                    break;

                default:
                    VisitExpressionChildren(expression, output, context);
                    break;
            }
        }

        private void VisitExpressionChildren(
            ExpressionSyntax expression,
            List<DocumentSymbolItem> output,
            ExpressionContext context)
        {
            CheckCancellation();
            switch (expression)
            {
                case FunctionExpressionSyntax function:
                    VisitFunctionExpressionChildren(function, output);
                    break;

                case ArrowFunctionSyntax arrow:
                    VisitArrowFunctionChildren(arrow, output);
                    break;

                case ClassExpressionSyntax @class:
                    VisitClassExpressionChildren(@class, output);
                    break;

                case ObjectLiteralExpressionSyntax objectLiteral:
                    foreach (var property in objectLiteral.Properties)
                    {
                        VisitObjectLiteralElement(property, output);
                    }

                    break;

                case ArrayLiteralExpressionSyntax arrayLiteral:
                    foreach (var element in arrayLiteral.Elements)
                    {
                        VisitExpression(element, output, ExpressionContext.None);
                    }

                    break;

                case ParenthesizedExpressionSyntax parenthesized:
                    VisitExpression(
                        parenthesized.Expression,
                        output,
                        new ExpressionContext(context.DefaultLabel, null, null));
                    break;

                case PrefixUnaryExpressionSyntax prefix:
                    VisitExpression(prefix.Operand, output, ExpressionContext.None);
                    break;

                case PostfixUnaryExpressionSyntax postfix:
                    VisitExpression(postfix.Operand, output, ExpressionContext.None);
                    break;

                case BinaryExpressionSyntax binary:
                    VisitExpression(binary.Left, output, ExpressionContext.None);
                    VisitExpression(
                        binary.Right,
                        output,
                        ExpressionContext.ForAssigned(GetAssignedNameFromExpression(binary.Left)));
                    break;

                case AssignmentExpressionSyntax assignment:
                    VisitExpression(assignment.Left, output, ExpressionContext.None);
                    VisitExpression(
                        assignment.Right,
                        output,
                        ExpressionContext.ForAssigned(GetAssignedNameFromExpression(assignment.Left)));
                    break;

                case ConditionalExpressionSyntax conditional:
                    VisitExpression(conditional.Condition, output, ExpressionContext.None);
                    VisitExpression(conditional.WhenTrue, output, ExpressionContext.None);
                    VisitExpression(conditional.WhenFalse, output, ExpressionContext.None);
                    break;

                case CallExpressionSyntax call:
                    VisitExpression(call.Expression, output, ExpressionContext.None);
                    var callLabel = BuildCallContextLabel(call);
                    foreach (var argument in call.Arguments)
                    {
                        VisitExpression(argument, output, ExpressionContext.ForCallArgument(callLabel));
                    }

                    break;

                case NewExpressionSyntax @new:
                    VisitExpression(@new.Expression, output, ExpressionContext.None);
                    foreach (var argument in @new.Arguments)
                    {
                        VisitExpression(argument, output, ExpressionContext.None);
                    }

                    break;

                case PropertyAccessExpressionSyntax propertyAccess:
                    VisitExpression(propertyAccess.Expression, output, ExpressionContext.None);
                    break;

                case ElementAccessExpressionSyntax elementAccess:
                    VisitExpression(elementAccess.Expression, output, ExpressionContext.None);
                    VisitExpression(elementAccess.ArgumentExpression, output, ExpressionContext.None);
                    break;

                case TemplateExpressionSyntax template:
                    foreach (var span in template.Spans)
                    {
                        VisitExpression(span.Expression, output, ExpressionContext.None);
                    }

                    break;

                case TaggedTemplateExpressionSyntax tagged:
                    VisitExpression(tagged.Tag, output, ExpressionContext.None);
                    VisitExpression(tagged.Template, output, ExpressionContext.None);
                    break;

                case AsExpressionSyntax asExpression:
                    VisitExpression(asExpression.Expression, output, ExpressionContext.None);
                    break;

                case NonNullExpressionSyntax nonNull:
                    VisitExpression(nonNull.Expression, output, ExpressionContext.None);
                    break;

                case InstantiationExpressionSyntax instantiation:
                    VisitExpression(instantiation.Expression, output, ExpressionContext.None);
                    break;

                case TypeAssertionExpressionSyntax typeAssertion:
                    VisitExpression(typeAssertion.Expression, output, ExpressionContext.None);
                    break;

                case YieldExpressionSyntax yieldExpression:
                    VisitExpression(yieldExpression.Expression, output, ExpressionContext.None);
                    break;

                case SpreadElementSyntax spread:
                    VisitExpression(spread.Expression, output, ExpressionContext.None);
                    break;

                case JsxAttributesSyntax attributes:
                    VisitJsxAttributes(attributes, output);
                    break;

                case JsxOpeningElementSyntax opening:
                    VisitJsxAttributes(opening.Attributes, output);
                    break;

                case JsxSelfClosingElementSyntax selfClosing:
                    VisitJsxAttributes(selfClosing.Attributes, output);
                    break;

                case JsxElementSyntax jsxElement:
                    VisitJsxAttributes(jsxElement.OpeningElement.Attributes, output);
                    foreach (var child in jsxElement.Children)
                    {
                        VisitExpression(child, output, ExpressionContext.None);
                    }

                    break;

                case JsxFragmentSyntax jsxFragment:
                    foreach (var child in jsxFragment.Children)
                    {
                        VisitExpression(child, output, ExpressionContext.None);
                    }

                    break;

                case JsxExpressionSyntax jsxExpression:
                    VisitExpression(jsxExpression.Expression, output, ExpressionContext.None);
                    break;
            }
        }

        private void VisitFunctionExpressionChildren(
            FunctionExpressionSyntax function,
            List<DocumentSymbolItem> output)
        {
            VisitParameterInitializers(function.Declaration.Parameters, output);
            if (function.Declaration.Body is { } body)
            {
                VisitStatements(body.Statements, output);
            }
        }

        private void VisitArrowFunctionChildren(
            ArrowFunctionSyntax arrow,
            List<DocumentSymbolItem> output)
        {
            VisitParameterInitializers(arrow.Parameters, output);
            switch (arrow.Body)
            {
                case BlockSyntax block:
                    VisitStatements(block.Statements, output);
                    break;

                case ExpressionSyntax expression:
                    VisitExpression(expression, output, ExpressionContext.None);
                    break;
            }
        }

        private void VisitClassExpressionChildren(
            ClassExpressionSyntax @class,
            List<DocumentSymbolItem> output)
        {
            VisitHeritageExpressions(@class.HeritageClauses, output);
            foreach (var member in @class.Members)
            {
                VisitClassElement(member, output);
            }
        }

        private void VisitHeritageExpressions(
            IReadOnlyList<HeritageClauseSyntax> clauses,
            List<DocumentSymbolItem> output)
        {
            foreach (var clause in clauses)
            {
                foreach (var type in clause.Types)
                {
                    VisitExpression(type.Expression, output, ExpressionContext.None);
                }
            }
        }

        private void VisitParameterInitializers(
            IReadOnlyList<ParameterSyntax> parameters,
            List<DocumentSymbolItem> output)
        {
            foreach (var parameter in parameters)
            {
                if (parameter.Initializer is not null)
                {
                    VisitExpression(parameter.Initializer, output, ExpressionContext.None);
                }
            }
        }

        private void VisitJsxAttributes(JsxAttributesSyntax attributes, List<DocumentSymbolItem> output)
        {
            foreach (var property in attributes.Properties)
            {
                VisitObjectLiteralElement(property, output);
            }
        }

        private void VisitObjectLiteralElement(
            ObjectLiteralElementSyntax element,
            List<DocumentSymbolItem> output)
        {
            CheckCancellation();
            switch (element)
            {
                case PropertyAssignmentSyntax property:
                    var name = GetNameText(property.Name);
                    if (name.Length == 0)
                    {
                        return;
                    }

                    var children = CollectChildrenOf(property.Initializer);
                    AddSymbol(
                        output,
                        name,
                        DocumentSymbolKind.Property,
                        property.Span,
                        property.Name.Span,
                        children);
                    break;

                case ShorthandPropertyAssignmentSyntax shorthand:
                    AddNamedSymbol(
                        shorthand.Name,
                        DocumentSymbolKind.Property,
                        shorthand.Span,
                        [],
                        output);
                    break;

                case SpreadAssignmentSyntax spread:
                    var spreadName = GetExpressionNameText(spread.Expression);
                    if (spreadName.Length > 0)
                    {
                        AddSymbol(
                            output,
                            spreadName,
                            DocumentSymbolKind.Property,
                            spread.Span,
                            spread.Expression.Span,
                            []);
                    }

                    break;

                case ClassElementSyntax classElement:
                    VisitClassElement(classElement, output);
                    break;

                case JsxAttributeSyntax attribute:
                    VisitExpression(attribute.Initializer, output, ExpressionContext.None);
                    break;

                case JsxSpreadAttributeSyntax spreadAttribute:
                    VisitExpression(spreadAttribute.Expression, output, ExpressionContext.None);
                    break;
            }
        }

        private void VisitFunctionExpression(
            FunctionExpressionSyntax function,
            List<DocumentSymbolItem> output,
            ExpressionContext context)
        {
            var name = GetNameText(function.Declaration.Name);
            TextSpan? selectionSpan = null;
            if (name.Length > 0)
            {
                selectionSpan = function.Declaration.Name.Span;
            }
            else
            {
                (name, selectionSpan) = ResolveFunctionLikeName(
                    function.Declaration.Modifiers,
                    context);
            }

            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Function,
                function.Span,
                selectionSpan,
                CollectBlock(function.Declaration.Body));
        }

        private void VisitArrowFunction(
            ArrowFunctionSyntax arrow,
            List<DocumentSymbolItem> output,
            ExpressionContext context)
        {
            var (name, selectionSpan) = ResolveFunctionLikeName(arrow.Modifiers, context);
            AddSymbol(
                output,
                name,
                DocumentSymbolKind.Function,
                arrow.Span,
                selectionSpan,
                CollectChildrenOf(arrow.Body));
        }

        private static (string Name, TextSpan? SelectionSpan) ResolveFunctionLikeName(
            SyntaxModifiers modifiers,
            ExpressionContext context)
        {
            if (context.AssignedName is { Length: > 0 } assigned)
            {
                return (assigned, null);
            }

            if (context.DefaultLabel is { Length: > 0 } defaultLabel)
            {
                return (defaultLabel, null);
            }

            if ((modifiers & SyntaxModifiers.Default) != 0)
            {
                return ("default", null);
            }

            if (context.CallLabel is { Length: > 0 } callLabel)
            {
                return (callLabel, null);
            }

            return ("<function>", null);
        }

        private string GetAssignedNameFromExpression(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case IdentifierExpressionSyntax identifier:
                    return identifier.Value;

                case IdentifierNameSyntax identifierName:
                    return identifierName.Value;

                case PropertyAccessExpressionSyntax propertyAccess:
                    return propertyAccess.Name.Value;

                case ElementAccessExpressionSyntax elementAccess:
                    var argument = SkipParentheses(elementAccess.ArgumentExpression);
                    if (argument is LiteralExpressionSyntax literal &&
                        literal.Kind is SyntaxKind.StringLiteralExpression or SyntaxKind.NumericLiteralExpression)
                    {
                        return source.ToString(literal.Span);
                    }

                    return string.Empty;

                default:
                    return string.Empty;
            }
        }

        private static ExpressionSyntax SkipParentheses(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized)
            {
                expression = parenthesized.Expression;
            }

            return expression;
        }

        private string? BuildCallContextLabel(CallExpressionSyntax call)
        {
            var rawName = GetCallExpressionName(call.Expression);
            if (rawName.Length == 0)
            {
                return null;
            }

            var name = CleanCallbackText(rawName);
            if (Encoding.UTF8.GetByteCount(name) > MaxSymbolNameLength)
            {
                return name + " callback";
            }

            var arguments = CleanCallbackText(GetCallExpressionLiteralArguments(call));
            return name + "(" + arguments + ") callback";
        }

        private static string GetCallExpressionName(ExpressionSyntax expression) => expression switch
        {
            IdentifierExpressionSyntax identifier => identifier.Value,
            IdentifierNameSyntax identifier => identifier.Value,
            PropertyAccessExpressionSyntax propertyAccess =>
                GetCallExpressionName(propertyAccess.Expression) is { Length: > 0 } left
                    ? left + "." + propertyAccess.Name.Value
                    : propertyAccess.Name.Value,
            _ => string.Empty,
        };

        private string GetCallExpressionLiteralArguments(CallExpressionSyntax call)
        {
            var parts = new List<string>();
            foreach (var argument in call.Arguments)
            {
                if (argument is LiteralExpressionSyntax literal &&
                    literal.Kind is SyntaxKind.StringLiteralExpression or SyntaxKind.NoSubstitutionTemplateLiteral)
                {
                    parts.Add(source.ToString(literal.Span));
                }
                else if (argument is TemplateExpressionSyntax)
                {
                    parts.Add(source.ToString(argument.Span));
                }
            }

            return string.Join(", ", parts);
        }

        private static string CleanCallbackText(string text)
        {
            var truncated = TruncateByRunes(text, MaxSymbolNameLength, out var wasTruncated);
            if (wasTruncated)
            {
                truncated += "...";
            }

            var builder = new StringBuilder(truncated.Length);
            foreach (var character in truncated)
            {
                if (character is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029')
                {
                    continue;
                }

                builder.Append(character);
            }

            return builder.ToString();
        }

        private static string TruncateByRunes(string text, int maxLength, out bool truncated)
        {
            var enumerator = text.EnumerateRunes();
            var count = 0;
            var builder = new StringBuilder(text.Length);
            truncated = false;
            foreach (var rune in enumerator)
            {
                if (count >= maxLength)
                {
                    truncated = true;
                    break;
                }

                builder.Append(rune.ToString());
                count++;
            }

            return truncated ? builder.ToString() : text;
        }

        private void AddNamedSymbol(
            NameSyntax nameNode,
            DocumentSymbolKind kind,
            TextSpan rangeSpan,
            IReadOnlyList<DocumentSymbolItem> children,
            List<DocumentSymbolItem> output,
            TextSpan? selectionSpan = null)
        {
            var name = GetNameText(nameNode);
            if (name.Length == 0)
            {
                return;
            }

            AddSymbol(
                output,
                name,
                kind,
                rangeSpan,
                selectionSpan ?? nameNode.Span,
                children);
        }

        private void AddSymbol(
            List<DocumentSymbolItem> output,
            string name,
            DocumentSymbolKind kind,
            TextSpan rangeSpan,
            TextSpan? selectionSpan,
            IReadOnlyList<DocumentSymbolItem> children)
        {
            CheckCancellation();
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            var truncated = TruncateByRunes(name, MaxSymbolNameLength, out var wasTruncated);
            if (wasTruncated)
            {
                name = truncated + "...";
            }

            var range = ToQueryRange(rangeSpan);
            QueryRange selectionRange;
            if (selectionSpan is { Length: > 0 } selection)
            {
                var start = Math.Clamp(selection.Start, rangeSpan.Start, rangeSpan.End);
                var end = Math.Clamp(selection.End, start, rangeSpan.End);
                selectionRange = ToQueryRange(new TextSpan(start, end - start));
            }
            else
            {
                var start = selectionSpan is { } emptySelection
                    ? Math.Clamp(emptySelection.Start, rangeSpan.Start, rangeSpan.End)
                    : Math.Clamp(rangeSpan.Start, 0, source.Length);
                selectionRange = ToQueryRange(new TextSpan(start, 0));
            }

            output.Add(new DocumentSymbolItem(name, kind, range, selectionRange, children));
        }

        private QueryRange ToQueryRange(TextSpan span)
        {
            var startOffset = Math.Clamp(span.Start, 0, source.Length);
            var endOffset = Math.Clamp(span.Start + span.Length, startOffset, source.Length);
            var start = source.GetLinePosition(startOffset);
            var end = source.GetLinePosition(endOffset);
            return new QueryRange(start.Line, start.Character, end.Line, end.Character);
        }

        private string GetNameText(SyntaxNode nameNode) => nameNode switch
        {
            IdentifierNameSyntax identifier => identifier.Value,
            IdentifierExpressionSyntax identifier => identifier.Value,
            LiteralNameSyntax literal => FormatLiteralName(literal.Kind, literal.Span),
            LiteralExpressionSyntax literal => FormatLiteralExpressionName(literal),
            ComputedPropertyNameSyntax computed => GetComputedNameText(computed),
            QualifiedNameSyntax qualified => qualified.Value,
            JsxNamespacedNameSyntax jsxName => jsxName.Value,
            _ => nameNode.Text,
        };

        private string GetNodeNameText(SyntaxNode nameNode) => nameNode switch
        {
            IdentifierNameSyntax identifier => identifier.Value,
            IdentifierExpressionSyntax identifier => identifier.Value,
            QualifiedNameSyntax qualified => qualified.Value,
            LiteralNameSyntax literal => FormatLiteralName(literal.Kind, literal.Span),
            LiteralExpressionSyntax literal => FormatLiteralExpressionName(literal),
            _ => nameNode.Text,
        };

        private string GetComputedNameText(ComputedPropertyNameSyntax computed)
        {
            if (computed.Expression is LiteralExpressionSyntax literal &&
                literal.Kind is SyntaxKind.StringLiteralExpression or
                    SyntaxKind.NoSubstitutionTemplateLiteral or
                    SyntaxKind.NumericLiteralExpression)
            {
                return FormatLiteralExpressionName(literal);
            }

            return computed.Text;
        }

        private string FormatLiteralExpressionName(LiteralExpressionSyntax literal) => literal.Kind switch
        {
            SyntaxKind.StringLiteralExpression => QuoteStringName(literal.CookedValue),
            SyntaxKind.NoSubstitutionTemplateLiteral => QuoteTemplateName(literal.CookedValue),
            _ => literal.Text,
        };

        private string FormatLiteralName(SyntaxKind kind, TextSpan span)
        {
            if (kind == SyntaxKind.StringLiteral)
            {
                var decoded = JsStringLiteralDecoder.DecodeQuoted(source.Slice(span));
                return QuoteStringName(decoded.Value);
            }

            if (kind == SyntaxKind.NoSubstitutionTemplateLiteral)
            {
                var decoded = JsStringLiteralDecoder.DecodeTemplate(source.Slice(span));
                return QuoteTemplateName(decoded.Value);
            }

            return source.ToString(span);
        }

        // Provenance: pinned typescript-go internal/ls/symbols.go getTextOfName and
        // internal/printer/utilities.go escapeStringWorker with NeverAsciiEscape.
        private static string QuoteStringName(string value) =>
            "\"" + EscapeDisplayString(value, '"') + "\"";

        private static string QuoteTemplateName(string value) =>
            "`" + EscapeDisplayString(value, '`') + "`";

        private static string EscapeDisplayString(string value, char quoteChar)
        {
            var builder = new StringBuilder(value.Length + 2);
            for (var index = 0; index < value.Length; index++)
            {
                var ch = value[index];
                if (char.IsHighSurrogate(ch) &&
                    index + 1 < value.Length &&
                    char.IsLowSurrogate(value[index + 1]))
                {
                    builder.Append(ch);
                    builder.Append(value[++index]);
                    continue;
                }

                if (char.IsSurrogate(ch))
                {
                    AppendUnicodeEscape(builder, ch);
                    continue;
                }

                var escape = ch == '\\' ||
                    (ch == '$' && quoteChar == '`' && index + 1 < value.Length && value[index + 1] == '{') ||
                    ch == quoteChar ||
                    ch is '\u2028' or '\u2029' or '\u0085' or '\r' ||
                    ch == '\n' && quoteChar != '`' ||
                    ch <= '\u001f';
                if (!escape)
                {
                    builder.Append(ch);
                    continue;
                }

                if (ch == '\r' &&
                    quoteChar == '`' &&
                    index + 1 < value.Length &&
                    value[index + 1] == '\n')
                {
                    builder.Append("\\r\\n");
                    index++;
                    continue;
                }

                switch (ch)
                {
                    case '\t': builder.Append("\\t"); break;
                    case '\v': builder.Append("\\v"); break;
                    case '\f': builder.Append("\\f"); break;
                    case '\b': builder.Append("\\b"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '"': builder.Append("\\\""); break;
                    case '\'': builder.Append("\\'"); break;
                    case '`': builder.Append("\\`"); break;
                    case '$': builder.Append("\\$"); break;
                    case '\u2028': builder.Append("\\u2028"); break;
                    case '\u2029': builder.Append("\\u2029"); break;
                    case '\u0085': builder.Append("\\u0085"); break;
                    case '\0':
                        builder.Append(index + 1 < value.Length &&
                            value[index + 1] is >= '0' and <= '9'
                                ? "\\x00"
                                : "\\0");
                        break;
                    default:
                        AppendUnicodeEscape(builder, ch);
                        break;
                }
            }

            return builder.ToString();
        }

        private static void AppendUnicodeEscape(StringBuilder builder, char value)
        {
            builder.Append("\\u");
            builder.Append(((int)value).ToString("X4", CultureInfo.InvariantCulture));
        }

        private string GetExpressionNameText(ExpressionSyntax expression) => expression switch
        {
            IdentifierExpressionSyntax identifier => identifier.Value,
            IdentifierNameSyntax identifier => identifier.Value,
            _ => source.ToString(expression.Span),
        };

        private static bool IsAnonymousName(string name) =>
            name is "<function>" or "<class>" or "export=" or "default" or "constructor" or
                "()" or "new()" or "[]" ||
            name.EndsWith(") callback", StringComparison.Ordinal);

        private DocumentSymbolItem[] MergeSymbols(IReadOnlyList<DocumentSymbolItem> symbols)
        {
            if (symbols.Count == 0)
            {
                return [];
            }

            var merged = new List<DocumentSymbolItem>(symbols.Count);
            Dictionary<string, int>? namespaces = null;
            foreach (var original in symbols)
            {
                CheckCancellation();
                var children = original.Children.Count == 0
                    ? original.Children
                    : MergeSymbols(original.Children);
                var symbol = ReferenceEquals(children, original.Children)
                    ? original
                    : original with { Children = children };
                if (symbol.Kind == DocumentSymbolKind.Namespace && !IsAnonymousName(symbol.Name))
                {
                    namespaces ??= new Dictionary<string, int>(StringComparer.Ordinal);
                    if (namespaces.TryGetValue(symbol.Name, out var targetIndex))
                    {
                        var target = merged[targetIndex];
                        var combined = new List<DocumentSymbolItem>(target.Children.Count + children.Count);
                        combined.AddRange(target.Children);
                        combined.AddRange(children);
                        var combinedChildren = MergeSymbols(combined);
                        Array.Sort(combinedChildren, CompareRanges);
                        merged[targetIndex] = target with { Children = combinedChildren };
                        continue;
                    }

                    namespaces[symbol.Name] = merged.Count;
                }

                merged.Add(symbol);
            }

            return merged.ToArray();
        }

        private static int CompareRanges(DocumentSymbolItem left, DocumentSymbolItem right)
        {
            var comparison = left.Range.StartLine.CompareTo(right.Range.StartLine);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.Range.StartCharacter.CompareTo(right.Range.StartCharacter);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.Range.EndLine.CompareTo(right.Range.EndLine);
            return comparison != 0
                ? comparison
                : left.Range.EndCharacter.CompareTo(right.Range.EndCharacter);
        }
    }
}

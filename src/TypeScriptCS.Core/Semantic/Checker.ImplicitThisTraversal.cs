using System.Runtime.CompilerServices;
using TypeScriptCS.Syntax;

namespace TypeScriptCS.Semantic;

public sealed partial class Checker
{
    // Provenance: pinned typescript-go 89d5d5b2849a0db0957065889ca58536fa6d2e4a.
    // The context-sensitivity predicates mirror internal/checker/checker.go
    // isContextSensitive, isContextSensitiveFunctionLikeDeclaration,
    // hasContextSensitiveReturnExpression, and hasContextSensitiveYieldExpression;
    // internal/ast/utilities.go HasContextSensitiveParameters and ForEachReturnStatement;
    // and internal/checker/utilities.go forEachYieldExpression. NodeFlagsContainsThis
    // follows internal/binder/binder.go GetContainerFlags, bindContainer, bind, and
    // bindChildren, where arrows and function type signatures propagate lexical `this`
    // while regular functions, methods, accessors, constructors, static blocks, and
    // interfaces reset their own container state.
    private static bool FunctionLikeIsContextSensitive(SyntaxNode node)
    {
        IReadOnlyList<TypeParameterSyntax> typeParameters;
        IReadOnlyList<ParameterSyntax> parameters;
        TypeSyntax? returnType;
        SyntaxNode? body;
        var isGenerator = false;
        var isArrow = false;
        switch (node)
        {
            case FunctionExpressionSyntax functionExpression:
                typeParameters = functionExpression.Declaration.TypeParameters;
                parameters = functionExpression.Declaration.Parameters;
                returnType = functionExpression.Declaration.ReturnType;
                body = functionExpression.Declaration.Body;
                isGenerator = functionExpression.Declaration.IsGenerator;
                break;
            case FunctionDeclarationSyntax functionDeclaration:
                typeParameters = functionDeclaration.TypeParameters;
                parameters = functionDeclaration.Parameters;
                returnType = functionDeclaration.ReturnType;
                body = functionDeclaration.Body;
                isGenerator = functionDeclaration.IsGenerator;
                break;
            case MethodDeclarationSyntax method:
                typeParameters = method.TypeParameters;
                parameters = method.Parameters;
                returnType = method.ReturnType;
                body = method.Body;
                isGenerator = method.IsGenerator;
                break;
            case ArrowFunctionSyntax arrow:
                typeParameters = arrow.TypeParameters;
                parameters = arrow.Parameters;
                returnType = arrow.ReturnType;
                body = arrow.Body;
                isArrow = true;
                break;
            default:
                return false;
        }

        if (typeParameters.Count == 0)
        {
            if (parameters.Any(static parameter => parameter.Type is null))
            {
                return true;
            }

            if (!isArrow &&
                !(parameters.Count > 0 &&
                  parameters[0].Name is IdentifierNameSyntax { Value: "this" }) &&
                ContainsThisInBinderContainer(node))
            {
                return true;
            }
        }

        if (HasContextSensitiveReturnExpression(typeParameters, returnType, body))
        {
            return true;
        }

        return isGenerator &&
            body is not null &&
            HasContextSensitiveYieldExpression(body);
    }

    private static bool HasContextSensitiveReturnExpression(
        IReadOnlyList<TypeParameterSyntax> typeParameters,
        TypeSyntax? returnType,
        SyntaxNode? body)
    {
        if (typeParameters.Count > 0 || returnType is not null || body is null)
        {
            return false;
        }

        if (body is ExpressionSyntax expression)
        {
            return IsContextSensitiveNode(expression);
        }

        return body is BlockSyntax block &&
            ForEachReturnStatement(
                block,
                static returnStatement =>
                    returnStatement.Expression is not null &&
                    IsContextSensitiveNode(returnStatement.Expression));
    }

    private static bool HasContextSensitiveYieldExpression(SyntaxNode body)
    {
        var stack = new Stack<SyntaxNode>();
        stack.Push(body);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            switch (node)
            {
                case YieldExpressionSyntax yieldExpression:
                    if (yieldExpression.Expression is not null)
                    {
                        if (IsContextSensitiveNode(yieldExpression.Expression))
                        {
                            return true;
                        }

                        stack.Push(yieldExpression.Expression);
                    }

                    continue;
                case EnumDeclarationSyntax or InterfaceDeclarationSyntax or
                    ModuleDeclarationSyntax or TypeAliasDeclarationSyntax:
                    continue;
                case FunctionDeclarationSyntax or FunctionExpressionSyntax or
                    MethodDeclarationSyntax or ConstructorDeclarationSyntax or
                    GetAccessorDeclarationSyntax or SetAccessorDeclarationSyntax or
                    ArrowFunctionSyntax or ClassStaticBlockDeclarationSyntax:
                    if (GetFunctionLikeName(node) is ComputedPropertyNameSyntax computedName)
                    {
                        stack.Push(computedName.Expression);
                    }

                    continue;
                case TypeSyntax:
                    continue;
                default:
                    PushBinderChildren(stack, node);
                    continue;
            }
        }

        return false;
    }

    private static NameSyntax? GetFunctionLikeName(SyntaxNode node) =>
        node switch
        {
            FunctionExpressionSyntax functionExpression => functionExpression.Declaration.Name,
            FunctionDeclarationSyntax functionDeclaration => functionDeclaration.Name,
            MethodDeclarationSyntax method => method.Name,
            GetAccessorDeclarationSyntax getter => getter.Name,
            SetAccessorDeclarationSyntax setter => setter.Name,
            _ => null,
        };

    private static bool IsContextSensitiveNode(SyntaxNode? node) =>
        node switch
        {
            FunctionExpressionSyntax or FunctionDeclarationSyntax or
                MethodDeclarationSyntax or ArrowFunctionSyntax =>
                FunctionLikeIsContextSensitive(node),
            ObjectLiteralExpressionSyntax objectLiteral =>
                objectLiteral.Properties.Any(static property => IsContextSensitiveNode(property)),
            ArrayLiteralExpressionSyntax arrayLiteral =>
                arrayLiteral.Elements.Any(static element => IsContextSensitiveNode(element)),
            ConditionalExpressionSyntax conditional =>
                IsContextSensitiveNode(conditional.WhenTrue) ||
                IsContextSensitiveNode(conditional.WhenFalse),
            BinaryExpressionSyntax binary
                when binary.OperatorToken is SyntaxKind.BarBarToken or SyntaxKind.QuestionQuestionToken =>
                IsContextSensitiveNode(binary.Left) ||
                IsContextSensitiveNode(binary.Right),
            PropertyAssignmentSyntax propertyAssignment =>
                IsContextSensitiveNode(propertyAssignment.Initializer),
            ParenthesizedExpressionSyntax parenthesized =>
                IsContextSensitiveNode(parenthesized.Expression),
            JsxAttributesSyntax jsxAttributes =>
                jsxAttributes.Properties.Any(static property => IsContextSensitiveNode(property)),
            JsxAttributeSyntax jsxAttribute =>
                jsxAttribute.Initializer is not null &&
                IsContextSensitiveNode(jsxAttribute.Initializer),
            JsxExpressionSyntax jsxExpression =>
                jsxExpression.Expression is not null &&
                IsContextSensitiveNode(jsxExpression.Expression),
            YieldExpressionSyntax yieldExpression =>
                yieldExpression.Expression is not null &&
                IsContextSensitiveNode(yieldExpression.Expression),
            _ => false,
        };

    private static bool ForEachReturnStatement(
        SyntaxNode node,
        Func<ReturnStatementSyntax, bool> visitor)
    {
        switch (node)
        {
            case ReturnStatementSyntax returnStatement:
                return visitor(returnStatement);
            case BlockSyntax block:
                return ForEachReturnStatement(block.Statements, visitor);
            case CaseBlockSyntax caseBlock:
                foreach (var clause in caseBlock.Clauses)
                {
                    if (ForEachReturnStatement(clause, visitor))
                    {
                        return true;
                    }
                }

                return false;
            case CaseClauseSyntax caseClause:
                return ForEachReturnStatement(caseClause.Statements, visitor);
            case DefaultClauseSyntax defaultClause:
                return ForEachReturnStatement(defaultClause.Statements, visitor);
            case IfStatementSyntax ifStatement:
                return ForEachReturnStatement(ifStatement.ThenStatement, visitor) ||
                    ifStatement.ElseStatement is not null &&
                    ForEachReturnStatement(ifStatement.ElseStatement, visitor);
            case DoStatementSyntax doStatement:
                return ForEachReturnStatement(doStatement.Statement, visitor);
            case WhileStatementSyntax whileStatement:
                return ForEachReturnStatement(whileStatement.Statement, visitor);
            case ForStatementSyntax forStatement:
                return ForEachReturnStatement(forStatement.Statement, visitor);
            case ForInStatementSyntax forInStatement:
                return ForEachReturnStatement(forInStatement.Statement, visitor);
            case ForOfStatementSyntax forOfStatement:
                return ForEachReturnStatement(forOfStatement.Statement, visitor);
            case WithStatementSyntax withStatement:
                return ForEachReturnStatement(withStatement.Statement, visitor);
            case SwitchStatementSyntax switchStatement:
                return ForEachReturnStatement(switchStatement.CaseBlock, visitor);
            case LabeledStatementSyntax labeledStatement:
                return ForEachReturnStatement(labeledStatement.Statement, visitor);
            case TryStatementSyntax tryStatement:
                return ForEachReturnStatement(tryStatement.TryBlock, visitor) ||
                    tryStatement.CatchClause is not null &&
                    ForEachReturnStatement(tryStatement.CatchClause, visitor) ||
                    tryStatement.FinallyBlock is not null &&
                    ForEachReturnStatement(tryStatement.FinallyBlock, visitor);
            case CatchClauseSyntax catchClause:
                return ForEachReturnStatement(catchClause.Block, visitor);
            default:
                return false;
        }
    }

    private static bool ForEachReturnStatement(
        IReadOnlyList<StatementSyntax> statements,
        Func<ReturnStatementSyntax, bool> visitor)
    {
        foreach (var statement in statements)
        {
            if (ForEachReturnStatement(statement, visitor))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsThisInBinderContainer(SyntaxNode container)
    {
        var stack = new Stack<SyntaxNode>();
        if (container is FunctionExpressionSyntax functionExpression)
        {
            PushBinderDecorators(stack, functionExpression);
            PushBinderChildren(stack, functionExpression.Declaration);
        }
        else
        {
            PushBinderChildren(stack, container);
        }

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is ThisExpressionSyntax or ThisTypeSyntax)
            {
                return true;
            }

            if (IsBinderThisBoundary(node))
            {
                continue;
            }

            PushBinderChildren(stack, node);
        }

        return false;
    }

    private static readonly ConditionalWeakTable<SyntaxNode, ContainsThisTypeSyntaxCache> ContainsThisTypeSyntaxCaches = new();

    private sealed class ContainsThisTypeSyntaxCache(bool value)
    {
        public bool Value { get; } = value;
    }

    internal static bool ContainsThisTypeSyntax(SyntaxNode container)
    {
        if (ContainsThisTypeSyntaxCaches.TryGetValue(container, out var cached))
        {
            return cached.Value;
        }

        var thisStarts = new List<int>();
        var nestedContainers = new List<SyntaxNode>();
        var stack = new Stack<SyntaxNode>();
        stack.Push(container);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is ThisTypeSyntax)
            {
                thisStarts.Add(node.Span.Start);
            }

            if (node is ClassDeclarationSyntax or InterfaceDeclarationSyntax or ClassExpressionSyntax)
            {
                nestedContainers.Add(node);
            }

            PushBinderChildren(stack, node);
        }

        thisStarts.Sort();
        bool ContainsThisInSpan(SyntaxNode candidate)
        {
            var index = thisStarts.BinarySearch(candidate.Span.Start);
            if (index < 0)
            {
                index = ~index;
            }

            return index < thisStarts.Count && thisStarts[index] < candidate.Span.End;
        }

        // Cache every visited class/interface/class-expression container from this one walk.
        // Nested declarations then resolve in O(1) instead of rescanning their subtrees.
        foreach (var nestedContainer in nestedContainers)
        {
            var contains = ContainsThisInSpan(nestedContainer);
            ContainsThisTypeSyntaxCaches.GetValue(
                nestedContainer,
                _ => new ContainsThisTypeSyntaxCache(contains));
        }

        return ContainsThisInSpan(container);
    }

    private static bool IsBinderThisBoundary(SyntaxNode node) =>
        node switch
        {
            FunctionDeclarationSyntax or FunctionExpressionSyntax or
                MethodDeclarationSyntax or ConstructorDeclarationSyntax or
                GetAccessorDeclarationSyntax or SetAccessorDeclarationSyntax or
                ClassStaticBlockDeclarationSyntax or InterfaceDeclarationSyntax or
                ModuleBlockSyntax => true,
            PropertyDeclarationSyntax { Initializer: not null } => true,
            _ => false,
        };

    private static void PushBinderDecorators(Stack<SyntaxNode> stack, SyntaxNode node)
    {
        if (!node.HasDecorators)
        {
            return;
        }

        var decorators = node.Decorators;
        for (var i = decorators.Count - 1; i >= 0; i--)
        {
            stack.Push(decorators[i].Expression);
        }
    }

    private static void PushReverse<TNode>(Stack<SyntaxNode> stack, IReadOnlyList<TNode>? nodes)
        where TNode : SyntaxNode
    {
        if (nodes is null)
        {
            return;
        }

        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            stack.Push(nodes[i]);
        }
    }

    private static void PushIfNotNull(Stack<SyntaxNode> stack, SyntaxNode? node)
    {
        if (node is not null)
        {
            stack.Push(node);
        }
    }

    internal static void PushBinderChildren(Stack<SyntaxNode> stack, SyntaxNode node)
    {
        PushBinderDecorators(stack, node);
        switch (node)
        {
            case SourceFileSyntax sourceFile:
                PushReverse(stack, sourceFile.Statements);
                return;
            case ComputedPropertyNameSyntax computedPropertyName:
                stack.Push(computedPropertyName.Expression);
                return;
            case QualifiedNameSyntax qualifiedName:
                stack.Push(qualifiedName.Left);
                return;
            case DecoratorSyntax decorator:
                stack.Push(decorator.Expression);
                return;
            case BindingElementSyntax bindingElement:
                PushIfNotNull(stack, bindingElement.Initializer);
                stack.Push(bindingElement.Name);
                PushIfNotNull(stack, bindingElement.PropertyName);
                return;
            case ObjectBindingPatternSyntax objectBindingPattern:
                PushReverse(stack, objectBindingPattern.Elements);
                return;
            case ArrayBindingPatternSyntax arrayBindingPattern:
                PushReverse(stack, arrayBindingPattern.Elements);
                return;
            case TypeParameterSyntax typeParameter:
                PushIfNotNull(stack, typeParameter.Default);
                PushIfNotNull(stack, typeParameter.Constraint);
                return;
            case InterfaceDeclarationSyntax interfaceDeclaration:
                PushReverse(stack, interfaceDeclaration.Members);
                PushReverse(stack, interfaceDeclaration.Extends);
                PushReverse(stack, interfaceDeclaration.TypeParameters);
                return;
            case TypeAliasDeclarationSyntax typeAliasDeclaration:
                stack.Push(typeAliasDeclaration.Type);
                PushReverse(stack, typeAliasDeclaration.TypeParameters);
                return;
            case VariableStatementSyntax variableStatement:
                stack.Push(variableStatement.DeclarationList);
                return;
            case VariableDeclarationListSyntax declarationList:
                PushReverse(stack, declarationList.Declarations);
                return;
            case VariableDeclarationSyntax declaration:
                PushIfNotNull(stack, declaration.Initializer);
                PushIfNotNull(stack, declaration.Type);
                stack.Push(declaration.Name);
                return;
            case ParameterSyntax parameter:
                PushIfNotNull(stack, parameter.Initializer);
                PushIfNotNull(stack, parameter.Type);
                stack.Push(parameter.Name);
                return;
            case FunctionDeclarationSyntax functionDeclaration:
                PushIfNotNull(stack, functionDeclaration.Body);
                PushIfNotNull(stack, functionDeclaration.ReturnType);
                PushReverse(stack, functionDeclaration.Parameters);
                PushReverse(stack, functionDeclaration.TypeParameters);
                return;
            case BlockSyntax block:
                PushReverse(stack, block.Statements);
                return;
            case ExpressionStatementSyntax expressionStatement:
                stack.Push(expressionStatement.Expression);
                return;
            case ReturnStatementSyntax returnStatement:
                PushIfNotNull(stack, returnStatement.Expression);
                return;
            case IfStatementSyntax ifStatement:
                PushIfNotNull(stack, ifStatement.ElseStatement);
                stack.Push(ifStatement.ThenStatement);
                stack.Push(ifStatement.Condition);
                return;
            case WhileStatementSyntax whileStatement:
                stack.Push(whileStatement.Statement);
                stack.Push(whileStatement.Condition);
                return;
            case ForStatementSyntax forStatement:
                stack.Push(forStatement.Statement);
                PushIfNotNull(stack, forStatement.Incrementor);
                PushIfNotNull(stack, forStatement.Condition);
                PushIfNotNull(stack, forStatement.InitializerExpression);
                PushIfNotNull(stack, forStatement.InitializerDeclaration);
                return;
            case ForInStatementSyntax forInStatement:
                stack.Push(forInStatement.Statement);
                stack.Push(forInStatement.Expression);
                PushIfNotNull(stack, forInStatement.InitializerExpression);
                PushIfNotNull(stack, forInStatement.InitializerDeclaration);
                return;
            case ForOfStatementSyntax forOfStatement:
                stack.Push(forOfStatement.Statement);
                stack.Push(forOfStatement.Expression);
                PushIfNotNull(stack, forOfStatement.InitializerExpression);
                PushIfNotNull(stack, forOfStatement.InitializerDeclaration);
                return;
            case DoStatementSyntax doStatement:
                stack.Push(doStatement.Condition);
                stack.Push(doStatement.Statement);
                return;
            case ThrowStatementSyntax throwStatement:
                stack.Push(throwStatement.Expression);
                return;
            case LabeledStatementSyntax labeledStatement:
                stack.Push(labeledStatement.Statement);
                return;
            case WithStatementSyntax withStatement:
                stack.Push(withStatement.Statement);
                stack.Push(withStatement.Expression);
                return;
            case SwitchStatementSyntax switchStatement:
                stack.Push(switchStatement.CaseBlock);
                stack.Push(switchStatement.Expression);
                return;
            case CaseBlockSyntax caseBlock:
                PushReverse(stack, caseBlock.Clauses);
                return;
            case CaseClauseSyntax caseClause:
                PushReverse(stack, caseClause.Statements);
                stack.Push(caseClause.Expression);
                return;
            case DefaultClauseSyntax defaultClause:
                PushReverse(stack, defaultClause.Statements);
                return;
            case TryStatementSyntax tryStatement:
                PushIfNotNull(stack, tryStatement.FinallyBlock);
                PushIfNotNull(stack, tryStatement.CatchClause);
                stack.Push(tryStatement.TryBlock);
                return;
            case CatchClauseSyntax catchClause:
                stack.Push(catchClause.Block);
                PushIfNotNull(stack, catchClause.VariableDeclaration);
                return;
            case ImportDeclarationSyntax importDeclaration:
                PushIfNotNull(stack, importDeclaration.ImportAttributes);
                return;
            case ExportDeclarationSyntax exportDeclaration:
                PushIfNotNull(stack, exportDeclaration.ImportAttributes);
                return;
            case ExportAssignmentSyntax exportAssignment:
                stack.Push(exportAssignment.Expression);
                return;
            case ImportAttributeSyntax importAttribute:
                stack.Push(importAttribute.Value);
                stack.Push(importAttribute.Name);
                return;
            case ImportAttributesSyntax importAttributes:
                PushReverse(stack, importAttributes.Attributes);
                return;
            case ExternalModuleReferenceSyntax externalModuleReference:
                stack.Push(externalModuleReference.Expression);
                return;
            case ImportEqualsDeclarationSyntax importEqualsDeclaration:
                stack.Push(importEqualsDeclaration.ModuleReference);
                return;
            case ModuleDeclarationSyntax moduleDeclaration:
                PushIfNotNull(stack, moduleDeclaration.Body);
                stack.Push(moduleDeclaration.Name);
                return;
            case ModuleBlockSyntax moduleBlock:
                PushReverse(stack, moduleBlock.Statements);
                return;
            case EnumDeclarationSyntax enumDeclaration:
                PushReverse(stack, enumDeclaration.Members);
                return;
            case EnumMemberSyntax enumMember:
                PushIfNotNull(stack, enumMember.Initializer);
                stack.Push(enumMember.Name);
                return;
            case ExpressionWithTypeArgumentsSyntax expressionWithTypeArguments:
                PushReverse(stack, expressionWithTypeArguments.TypeArguments);
                stack.Push(expressionWithTypeArguments.Expression);
                return;
            case HeritageClauseSyntax heritageClause:
                PushReverse(stack, heritageClause.Types);
                return;
            case ClassDeclarationSyntax classDeclaration:
                PushReverse(stack, classDeclaration.Members);
                PushReverse(stack, classDeclaration.HeritageClauses);
                PushReverse(stack, classDeclaration.TypeParameters);
                return;
            case ClassExpressionSyntax classExpression:
                PushReverse(stack, classExpression.Members);
                PushReverse(stack, classExpression.HeritageClauses);
                PushReverse(stack, classExpression.TypeParameters);
                return;
            case ClassStaticBlockDeclarationSyntax staticBlock:
                stack.Push(staticBlock.Body);
                return;
            case ConstructorDeclarationSyntax constructor:
                PushIfNotNull(stack, constructor.Body);
                PushIfNotNull(stack, constructor.ReturnType);
                PushReverse(stack, constructor.Parameters);
                PushReverse(stack, constructor.TypeParameters);
                return;
            case PropertyDeclarationSyntax propertyDeclaration:
                PushIfNotNull(stack, propertyDeclaration.Initializer);
                PushIfNotNull(stack, propertyDeclaration.Type);
                stack.Push(propertyDeclaration.Name);
                return;
            case MethodDeclarationSyntax method:
                PushIfNotNull(stack, method.Body);
                PushIfNotNull(stack, method.ReturnType);
                PushReverse(stack, method.Parameters);
                PushReverse(stack, method.TypeParameters);
                stack.Push(method.Name);
                return;
            case GetAccessorDeclarationSyntax getter:
                PushIfNotNull(stack, getter.Body);
                PushIfNotNull(stack, getter.ReturnType);
                PushReverse(stack, getter.Parameters);
                stack.Push(getter.Name);
                return;
            case SetAccessorDeclarationSyntax setter:
                PushIfNotNull(stack, setter.Body);
                PushIfNotNull(stack, setter.ReturnType);
                PushReverse(stack, setter.Parameters);
                stack.Push(setter.Name);
                return;
            case ClassIndexSignatureSyntax classIndexSignature:
                stack.Push(classIndexSignature.ValueType);
                stack.Push(classIndexSignature.KeyType);
                return;
            case TypeReferenceSyntax typeReference:
                PushReverse(stack, typeReference.TypeArguments);
                stack.Push(typeReference.TypeName);
                return;
            case ArrayTypeSyntax arrayType:
                stack.Push(arrayType.ElementType);
                return;
            case TupleTypeSyntax tupleType:
                PushReverse(stack, tupleType.Elements);
                return;
            case UnionTypeSyntax unionType:
                PushReverse(stack, unionType.Types);
                return;
            case IntersectionTypeSyntax intersectionType:
                PushReverse(stack, intersectionType.Types);
                return;
            case ParenthesizedTypeSyntax parenthesizedType:
                stack.Push(parenthesizedType.Type);
                return;
            case LiteralTypeSyntax literalType:
                stack.Push(literalType.Literal);
                return;
            case ObjectTypeSyntax objectType:
                PushReverse(stack, objectType.Members);
                return;
            case PropertySignatureSyntax propertySignature:
                PushIfNotNull(stack, propertySignature.Initializer);
                PushIfNotNull(stack, propertySignature.Type);
                stack.Push(propertySignature.Name);
                return;
            case MethodSignatureSyntax methodSignature:
                PushIfNotNull(stack, methodSignature.ReturnType);
                PushReverse(stack, methodSignature.Parameters);
                PushReverse(stack, methodSignature.TypeParameters);
                stack.Push(methodSignature.Name);
                return;
            case CallSignatureSyntax callSignature:
                PushIfNotNull(stack, callSignature.ReturnType);
                PushReverse(stack, callSignature.Parameters);
                PushReverse(stack, callSignature.TypeParameters);
                return;
            case ConstructSignatureSyntax constructSignature:
                PushIfNotNull(stack, constructSignature.ReturnType);
                PushReverse(stack, constructSignature.Parameters);
                PushReverse(stack, constructSignature.TypeParameters);
                return;
            case IndexSignatureSyntax indexSignature:
                stack.Push(indexSignature.ValueType);
                stack.Push(indexSignature.KeyType);
                return;
            case ConditionalTypeSyntax conditionalType:
                stack.Push(conditionalType.FalseType);
                stack.Push(conditionalType.TrueType);
                stack.Push(conditionalType.ExtendsType);
                stack.Push(conditionalType.CheckType);
                return;
            case InferTypeSyntax inferType:
                PushIfNotNull(stack, inferType.Constraint);
                return;
            case MappedTypeSyntax mappedType:
                PushIfNotNull(stack, mappedType.Type);
                PushIfNotNull(stack, mappedType.NameType);
                stack.Push(mappedType.Constraint);
                return;
            case IndexedAccessTypeSyntax indexedAccessType:
                stack.Push(indexedAccessType.IndexType);
                stack.Push(indexedAccessType.ObjectType);
                return;
            case KeyOfTypeSyntax keyOfType:
                stack.Push(keyOfType.Type);
                return;
            case TypeOperatorSyntax typeOperator:
                stack.Push(typeOperator.Type);
                return;
            case TypeQuerySyntax typeQuery:
                PushReverse(stack, typeQuery.TypeArguments);
                stack.Push(typeQuery.ExpressionName);
                return;
            case TypePredicateSyntax typePredicate:
                PushIfNotNull(stack, typePredicate.Type);
                return;
            case FunctionTypeSyntax functionType:
                PushIfNotNull(stack, functionType.ReturnType);
                PushReverse(stack, functionType.Parameters);
                PushReverse(stack, functionType.TypeParameters);
                return;
            case RestTypeSyntax restType:
                stack.Push(restType.Type);
                return;
            case OptionalTypeSyntax optionalType:
                stack.Push(optionalType.Type);
                return;
            case NamedTupleMemberSyntax namedTupleMember:
                stack.Push(namedTupleMember.Type);
                return;
            case ImportTypeSyntax importType:
                PushReverse(stack, importType.TypeArguments);
                PushIfNotNull(stack, importType.Attributes);
                stack.Push(importType.Argument);
                return;
            case TemplateLiteralTypeSyntax templateLiteralType:
                PushReverse(stack, templateLiteralType.Spans);
                return;
            case TemplateLiteralTypeSpanSyntax templateLiteralTypeSpan:
                stack.Push(templateLiteralTypeSpan.Type);
                return;
            case ObjectLiteralExpressionSyntax objectLiteral:
                PushReverse(stack, objectLiteral.Properties);
                return;
            case PropertyAssignmentSyntax propertyAssignment:
                stack.Push(propertyAssignment.Initializer);
                stack.Push(propertyAssignment.Name);
                return;
            case ShorthandPropertyAssignmentSyntax shorthandPropertyAssignment:
                PushIfNotNull(stack, shorthandPropertyAssignment.Initializer);
                stack.Push(shorthandPropertyAssignment.Name);
                return;
            case SpreadAssignmentSyntax spreadAssignment:
                stack.Push(spreadAssignment.Expression);
                return;
            case SpreadElementSyntax spreadElement:
                stack.Push(spreadElement.Expression);
                return;
            case ArrayLiteralExpressionSyntax arrayLiteral:
                PushReverse(stack, arrayLiteral.Elements);
                return;
            case ParenthesizedExpressionSyntax parenthesizedExpression:
                stack.Push(parenthesizedExpression.Expression);
                return;
            case PrefixUnaryExpressionSyntax prefixUnary:
                stack.Push(prefixUnary.Operand);
                return;
            case PostfixUnaryExpressionSyntax postfixUnary:
                stack.Push(postfixUnary.Operand);
                return;
            case BinaryExpressionSyntax binaryExpression:
                stack.Push(binaryExpression.Right);
                stack.Push(binaryExpression.Left);
                return;
            case AssignmentExpressionSyntax assignmentExpression:
                stack.Push(assignmentExpression.Right);
                stack.Push(assignmentExpression.Left);
                return;
            case ConditionalExpressionSyntax conditionalExpression:
                stack.Push(conditionalExpression.WhenFalse);
                stack.Push(conditionalExpression.WhenTrue);
                stack.Push(conditionalExpression.Condition);
                return;
            case CallExpressionSyntax callExpression:
                PushReverse(stack, callExpression.Arguments);
                PushReverse(stack, callExpression.TypeArguments);
                stack.Push(callExpression.Expression);
                return;
            case NewExpressionSyntax newExpression:
                PushReverse(stack, newExpression.Arguments);
                PushReverse(stack, newExpression.TypeArguments);
                stack.Push(newExpression.Expression);
                return;
            case PropertyAccessExpressionSyntax propertyAccess:
                stack.Push(propertyAccess.Expression);
                return;
            case ElementAccessExpressionSyntax elementAccess:
                stack.Push(elementAccess.ArgumentExpression);
                stack.Push(elementAccess.Expression);
                return;
            case TemplateExpressionSyntax templateExpression:
                PushReverse(stack, templateExpression.Spans);
                return;
            case TemplateSpanSyntax templateSpan:
                stack.Push(templateSpan.Expression);
                return;
            case TaggedTemplateExpressionSyntax taggedTemplate:
                PushReverse(stack, taggedTemplate.TypeArguments);
                stack.Push(taggedTemplate.Template);
                stack.Push(taggedTemplate.Tag);
                return;
            case ArrowFunctionSyntax arrow:
                stack.Push(arrow.Body);
                PushIfNotNull(stack, arrow.ReturnType);
                PushReverse(stack, arrow.Parameters);
                PushReverse(stack, arrow.TypeParameters);
                return;
            case AsExpressionSyntax asExpression:
                stack.Push(asExpression.Type);
                stack.Push(asExpression.Expression);
                return;
            case NonNullExpressionSyntax nonNullExpression:
                stack.Push(nonNullExpression.Expression);
                return;
            case InstantiationExpressionSyntax instantiationExpression:
                PushReverse(stack, instantiationExpression.TypeArguments);
                stack.Push(instantiationExpression.Expression);
                return;
            case TypeAssertionExpressionSyntax typeAssertion:
                stack.Push(typeAssertion.Expression);
                stack.Push(typeAssertion.Type);
                return;
            case YieldExpressionSyntax yieldExpression:
                PushIfNotNull(stack, yieldExpression.Expression);
                return;
            case FunctionExpressionSyntax functionExpression:
                stack.Push(functionExpression.Declaration);
                return;
            case JsxElementSyntax jsxElement:
                stack.Push(jsxElement.ClosingElement);
                PushReverse(stack, jsxElement.Children);
                stack.Push(jsxElement.OpeningElement);
                return;
            case JsxFragmentSyntax jsxFragment:
                PushReverse(stack, jsxFragment.Children);
                return;
            case JsxOpeningElementSyntax jsxOpeningElement:
                PushReverse(stack, jsxOpeningElement.TypeArguments);
                stack.Push(jsxOpeningElement.Attributes);
                stack.Push(jsxOpeningElement.TagName);
                return;
            case JsxSelfClosingElementSyntax jsxSelfClosingElement:
                PushReverse(stack, jsxSelfClosingElement.TypeArguments);
                stack.Push(jsxSelfClosingElement.Attributes);
                stack.Push(jsxSelfClosingElement.TagName);
                return;
            case JsxClosingElementSyntax jsxClosingElement:
                stack.Push(jsxClosingElement.TagName);
                return;
            case JsxAttributesSyntax jsxAttributes:
                PushReverse(stack, jsxAttributes.Properties);
                return;
            case JsxAttributeSyntax jsxAttribute:
                PushIfNotNull(stack, jsxAttribute.Initializer);
                stack.Push(jsxAttribute.Name);
                return;
            case JsxSpreadAttributeSyntax jsxSpreadAttribute:
                stack.Push(jsxSpreadAttribute.Expression);
                return;
            case JsxExpressionSyntax jsxExpression:
                PushIfNotNull(stack, jsxExpression.Expression);
                return;
            default:
                return;
        }
    }
}

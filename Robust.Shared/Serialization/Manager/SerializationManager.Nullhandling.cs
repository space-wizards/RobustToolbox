using System;
using System.Diagnostics;
using System.Linq.Expressions;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Utility;

namespace Robust.Shared.Serialization.Manager;

public sealed partial class SerializationManager
{
    //null values are the bane of my existence ~<paul

    private static Expression GetNullExpression(Expression managerConst, Type type)
    {
        return type.IsValueType
            ? Expression.Call(managerConst, nameof(GetNullable), new[] { type })
            : Expression.Constant(null, type);
    }

    private T? GetNullable<T>() where T : struct
    {
        return null;
    }

    private static Expression WrapNullableIfNeededExpression(Expression expr, bool nullable)
    {
        if (nullable && expr.Type.IsValueType && !expr.Type.IsNullable())
            return Expression.New(expr.Type.EnsureNullableType().GetConstructor(new[] { expr.Type })!, expr);
        return expr;
    }

    private T GetValueOrDefault<T>(object? value) where T : struct
    {
        return value as T? ?? default;
    }

    /// <inheritdoc cref="DataNode.IsNull"/>
    public static bool IsNull(DataNode node)
    {
        return node.IsNull;
    }

    /// <summary>
    /// Creates and returns a new <see cref="ValueDataNode"/> that evaluates to null.
    /// </summary>
    /// <returns>A new instance of the null <see cref="ValueDataNode"/></returns>
    /// <seealso cref="ValueDataNode.Null"/>
    /// <seealso cref="DataNode.IsNull"/>
    public ValueDataNode NullNode() => ValueDataNode.Null();

    private static Expression StructNullHasValue(Expression valueExpression)
    {
        Debug.Assert(valueExpression.Type.IsValueType);
        Debug.Assert(valueExpression.Type.IsNullable());
        return Expression.Property(valueExpression, "HasValue");
    }
}

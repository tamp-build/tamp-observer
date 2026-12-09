using System.Linq.Expressions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>Composes LINQ predicates into one boolean expression Marten can translate. Marten cannot translate an
/// invoked lambda, so each predicate's body is rebound onto a single shared parameter rather than called.</summary>
public static class PredicateComposition
{
    /// <summary>The OR of <paramref name="predicates"/>; false when there are none.</summary>
    public static Expression<Func<T, bool>> AnyOf<T>(IEnumerable<Expression<Func<T, bool>>> predicates)
    {
        ArgumentNullException.ThrowIfNull(predicates);
        var parameter = Expression.Parameter(typeof(T), "x");
        Expression? body = null;
        foreach (var p in predicates)
        {
            var rebound = new Rebind(p.Parameters[0], parameter).Visit(p.Body);
            body = body is null ? rebound : Expression.OrElse(body, rebound);
        }
        return Expression.Lambda<Func<T, bool>>(body ?? Expression.Constant(false), parameter);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}

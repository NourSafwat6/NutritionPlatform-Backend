using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NutritionPlatform.Infrastructure.Persistence;

internal sealed class TenantQueryGuard : DbCommandInterceptor, IQueryExpressionInterceptor
{
    internal static readonly TenantQueryGuard Instance = new();

    public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        => new GuardVisitor().Visit(queryExpression);

    private sealed class GuardVisitor : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Method.Name is "IgnoreQueryFilters" or "ExecuteDelete" or "ExecuteUpdate")
                throw new InvalidOperationException("Unscoped or bulk operations are disabled.");
            return base.VisitMethodCall(node);
        }

        protected override Expression VisitExtension(Expression node)
        {
            // EF 10 exposes raw roots only in Query.Internal. Retest both on every EF upgrade.
#pragma warning disable EF1001
            if (node is Microsoft.EntityFrameworkCore.Query.Internal.FromSqlQueryRootExpression
                or Microsoft.EntityFrameworkCore.Query.Internal.SqlQueryRootExpression)
#pragma warning restore EF1001
                throw new InvalidOperationException("Raw SQL is disabled.");
            return base.VisitExtension(node);
        }
    }

    public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
    {
        if (eventData.CommandSource is CommandSource.ExecuteSqlRaw or CommandSource.FromSqlQuery)
            throw new InvalidOperationException("Raw SQL is disabled.");
        return result;
    }
}

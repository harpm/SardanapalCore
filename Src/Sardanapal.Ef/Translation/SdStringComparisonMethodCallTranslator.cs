using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace Sardanapal.Ef.Translation;

public class SdStringComparisonMethodCallTranslator : IMethodCallTranslator
{
    private const string _lowerFunctionName = "LOWER";
    private const char _likeEscapeChar = '\\';
    private static readonly char[] _likeWildChars = { '%', '_', '[' };
    private static readonly MethodInfo _containsWithStringComparisonMethod = typeof(string).GetMethods()
            .Where(m => m.Name == nameof(string.Contains) && m.GetParameters().Length == 2
                && m.GetParameters()[0].ParameterType == typeof(string)
                && m.GetParameters()[1].ParameterType == typeof(StringComparison))
            .First();

    private readonly ISqlExpressionFactory _sqlExpressionFactory;

    public SdStringComparisonMethodCallTranslator(ISqlExpressionFactory sqlExpressionFactory)
    {
        _sqlExpressionFactory = sqlExpressionFactory;
    }

    public SqlExpression? Translate(SqlExpression? instance, MethodInfo method, IReadOnlyList<SqlExpression> arguments
        , IDiagnosticsLogger<DbLoggerCategory.Query> logger)
    {
        if (instance is null || !method.Equals(_containsWithStringComparisonMethod) || arguments.Count != 2)
        {
            return null;
        }

        if (arguments[1] is not SqlConstantExpression comparisonConstant
            || comparisonConstant.Value is not StringComparison comparison
            || comparison != StringComparison.OrdinalIgnoreCase)
        {
            return null;
        }

        if (arguments[0] is not SqlConstantExpression patternConstant || patternConstant.Value is not string keyword)
        {
            return null;
        }

        RelationalTypeMapping? stringTypeMapping = instance.TypeMapping ?? patternConstant.TypeMapping;
        SqlExpression loweredInstance = _sqlExpressionFactory.Function(_lowerFunctionName
            , new SqlExpression[] { instance }
            , nullable: true
            , argumentsPropagateNullability: new[] { true }
            , typeof(string)
            , stringTypeMapping);
        SqlExpression loweredPattern = _sqlExpressionFactory.Function(_lowerFunctionName
            , new SqlExpression[] { _sqlExpressionFactory.Constant($"%{EscapeLikePattern(keyword)}%", typeof(string), stringTypeMapping) }
            , nullable: true
            , argumentsPropagateNullability: new[] { true }
            , typeof(string)
            , stringTypeMapping);
        SqlExpression escapeChar = _sqlExpressionFactory.Constant(_likeEscapeChar.ToString(), typeof(string), stringTypeMapping);

        return _sqlExpressionFactory.Like(loweredInstance, loweredPattern, escapeChar);
    }

    private static string EscapeLikePattern(string pattern)
    {
        StringBuilder builder = new();

        foreach (char character in pattern)
        {
            if (character == _likeEscapeChar || Array.IndexOf(_likeWildChars, character) >= 0)
            {
                builder.Append(_likeEscapeChar);
            }

            builder.Append(character);
        }

        return builder.ToString();
    }
}

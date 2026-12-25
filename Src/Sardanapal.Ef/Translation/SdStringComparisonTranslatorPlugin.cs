using Microsoft.EntityFrameworkCore.Query;

namespace Sardanapal.Ef.Translation;

public class SdStringComparisonTranslatorPlugin : IMethodCallTranslatorPlugin
{
    public SdStringComparisonTranslatorPlugin(ISqlExpressionFactory sqlExpressionFactory)
    {
        Translators = new IMethodCallTranslator[] { new SdStringComparisonMethodCallTranslator(sqlExpressionFactory) };
    }

    public IEnumerable<IMethodCallTranslator> Translators { get; }
}

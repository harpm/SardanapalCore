// Licensed under the MIT license.

namespace Sardanapal.Share.Filters;

public class FilterExpressionException : Exception
{
    public FilterExpressionException(string message)
        : base(message)
    {
    }

    public FilterExpressionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

namespace Sardanapal.Share.Exceptions;

public class SdDataConflictException : Exception
{
    public SdDataConflictException(string message) : base(message)
    {
    }

    public SdDataConflictException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

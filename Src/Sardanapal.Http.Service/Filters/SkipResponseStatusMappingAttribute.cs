namespace Sardanapal.Http.Service.Filters
{
    /// <summary>Skips automatic HTTP status mapping for a controller or action.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
    public sealed class SkipResponseStatusMappingAttribute : Attribute
    {
    }
}

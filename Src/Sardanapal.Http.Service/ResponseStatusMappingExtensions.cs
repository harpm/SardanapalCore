using Microsoft.Extensions.DependencyInjection;
using Sardanapal.Http.Service.Filters;

namespace Sardanapal.Http.Service
{
    public static class ResponseStatusMappingExtensions
    {
        /// <summary>Maps MVC results containing an IResponse to their default HTTP status.</summary>
        public static IMvcBuilder AddSardanapalResponseStatusMapping(this IMvcBuilder builder)
        {
            return builder.AddMvcOptions(options => options.Filters.Add<ResponseStatusMappingFilter>());
        }
    }
}

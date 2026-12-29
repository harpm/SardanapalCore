using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;
using Sardanapal.ViewModel.Response;

namespace Sardanapal.Http.Service.Filters
{
    internal sealed class ResponseStatusMappingFilter(ILogger<ResponseStatusMappingFilter> logger) : IAlwaysRunResultFilter
    {
        public void OnResultExecuting(ResultExecutingContext context)
        {
            HttpResponse httpResponse = context.HttpContext.Response;
            if (httpResponse.HasStarted || httpResponse.StatusCode != StatusCodes.Status200OK ||
                context.ActionDescriptor.EndpointMetadata.OfType<SkipResponseStatusMappingAttribute>().Any())
            {
                return;
            }

            switch (context.Result)
            {
                case ObjectResult { StatusCode: null, Value: IResponse response } result:
                    result.StatusCode = MapStatusCode(response.StatusCode);
                    break;
                case JsonResult { StatusCode: null, Value: IResponse response } result:
                    result.StatusCode = MapStatusCode(response.StatusCode);
                    break;
            }
        }

        public void OnResultExecuted(ResultExecutedContext context)
        {
        }

        private int MapStatusCode(StatusCode statusCode)
        {
            switch (statusCode)
            {
                case StatusCode.Succeeded:
                    return StatusCodes.Status200OK;
                case StatusCode.Failed:
                case StatusCode.Canceled:
                    return StatusCodes.Status400BadRequest;
                case StatusCode.Forbidden:
                    return StatusCodes.Status403Forbidden;
                case StatusCode.NotExists:
                    return StatusCodes.Status404NotFound;
                case StatusCode.Duplicate:
                case StatusCode.Conflict:
                    return StatusCodes.Status409Conflict;
                case StatusCode.Exception:
                    return StatusCodes.Status500InternalServerError;
                default:
                    logger.LogWarning("Unmapped IResponse status code {ResponseStatusCode}", (int)statusCode);
                    return StatusCodes.Status500InternalServerError;
            }
        }
    }
}

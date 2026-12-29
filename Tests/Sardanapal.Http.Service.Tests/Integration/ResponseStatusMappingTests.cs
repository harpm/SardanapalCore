using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sardanapal.Http.Service.Filters;
using Sardanapal.ViewModel.Response;
using Xunit;
using ResultCode = Sardanapal.ViewModel.Response.StatusCode;

namespace Sardanapal.Http.Service.Tests.Integration
{
    public class ResponseStatusMappingTests
    {
        [Theory]
        [InlineData(StatusCode.Succeeded, HttpStatusCode.OK)]
        [InlineData(StatusCode.Failed, HttpStatusCode.BadRequest)]
        [InlineData(StatusCode.Canceled, HttpStatusCode.BadRequest)]
        [InlineData(StatusCode.Forbidden, HttpStatusCode.Forbidden)]
        [InlineData(StatusCode.NotExists, HttpStatusCode.NotFound)]
        [InlineData(StatusCode.Duplicate, HttpStatusCode.Conflict)]
        [InlineData(StatusCode.Conflict, HttpStatusCode.Conflict)]
        [InlineData(StatusCode.Exception, HttpStatusCode.InternalServerError)]
        [InlineData((StatusCode)255, HttpStatusCode.InternalServerError)]
        public async Task MapsGenericResponsesAndPreservesBody(StatusCode statusCode, HttpStatusCode expected)
        {
            using TestServer server = CreateServer();
            using HttpClient client = server.CreateClient();
            using HttpResponseMessage response = await client.GetAsync($"/status-mapping/generic/{(byte)statusCode}");
            using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            Assert.Equal(expected, response.StatusCode);
            Assert.Equal((byte)statusCode, body.RootElement.GetProperty("statusCode").GetByte());
            Assert.Equal("payload", body.RootElement.GetProperty("data").GetString());
        }

        [Theory]
        [InlineData("ordinary", HttpStatusCode.BadRequest)]
        [InlineData("json", HttpStatusCode.BadRequest)]
        [InlineData("skip-action", HttpStatusCode.OK)]
        [InlineData("skip-controller", HttpStatusCode.OK)]
        [InlineData("explicit-ok", HttpStatusCode.OK)]
        [InlineData("explicit-json", HttpStatusCode.Accepted)]
        [InlineData("direct", HttpStatusCode.Unauthorized)]
        [InlineData("created", HttpStatusCode.Created)]
        [InlineData("unrelated", HttpStatusCode.OK)]
        [InlineData("no-content", HttpStatusCode.NoContent)]
        public async Task RespectsExplicitStatusesAndOptOuts(string action, HttpStatusCode expected)
        {
            using TestServer server = CreateServer();
            using HttpClient client = server.CreateClient();
            using HttpResponseMessage response = await client.GetAsync($"/status-mapping/{action}");

            Assert.Equal(expected, response.StatusCode);
            if (action == "created")
            {
                Assert.Equal("/resource/1", response.Headers.Location?.OriginalString);
            }
        }

        private static TestServer CreateServer()
        {
            return new TestServer(new WebHostBuilder()
                .ConfigureServices(services => services.AddControllers()
                    .AddSardanapalResponseStatusMapping()
                    .AddApplicationPart(typeof(ResponseStatusTestController).Assembly))
                .Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        }
    }

    [ApiController]
    [Route("status-mapping")]
    public class ResponseStatusTestController : ControllerBase
    {
        [HttpGet("generic/{statusCode:int}")]
        public IResponse<string> Generic(int statusCode)
        {
            return new Response<string>(NullLogger.Instance) { StatusCode = (ResultCode)statusCode, Data = "payload" };
        }

        [HttpGet("ordinary")]
        public IResponse Ordinary()
        {
            return Failed();
        }

        [SkipResponseStatusMapping]
        [HttpGet("skip-action")]
        public IResponse SkipAction()
        {
            return Failed();
        }

        [HttpGet("json")]
        public JsonResult JsonEnvelope()
        {
            return new JsonResult(Failed());
        }

        [HttpGet("explicit-json")]
        public JsonResult ExplicitJson()
        {
            return new JsonResult(Failed()) { StatusCode = 202 };
        }

        [HttpGet("explicit-ok")]
        public IActionResult ExplicitOk()
        {
            return Ok(Failed());
        }

        [HttpGet("direct")]
        public IResponse Direct()
        {
            Response.StatusCode = 401;
            return Failed();
        }

        [HttpGet("created")]
        public IActionResult ExplicitCreated()
        {
            return Created("/resource/1", Failed());
        }

        [HttpGet("unrelated")]
        public object Unrelated()
        {
            return new { StatusCode = ResultCode.Failed };
        }

        [HttpGet("no-content")]
        public IActionResult NoBody()
        {
            return NoContent();
        }

        private static IResponse Failed()
        {
            return new Response(NullLogger.Instance) { StatusCode = ResultCode.Failed };
        }
    }

    [ApiController]
    [SkipResponseStatusMapping]
    [Route("status-mapping/skip-controller")]
    public class SkipResponseStatusTestController : ControllerBase
    {
        [HttpGet]
        public IResponse Get()
        {
            return new Response(NullLogger.Instance) { StatusCode = ResultCode.Failed };
        }
    }
}

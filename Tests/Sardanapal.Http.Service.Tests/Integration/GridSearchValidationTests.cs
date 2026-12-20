using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Sardanapal.ViewModel.Models;
using Xunit;

namespace Sardanapal.Http.Service.Tests.Integration;

public class GridSearchValidationTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"sortId":null,"dynamicField":null}""")]
    public async Task GetAll_ShouldAcceptMissingOrNullSortAndSearch(string json)
    {
        using var server = new TestServer(new WebHostBuilder()
            .ConfigureServices(services => services.AddControllers()
                .AddApplicationPart(typeof(GridSearchTestController).Assembly))
            .Configure(app => app.UseRouting().UseEndpoints(endpoints => endpoints.MapControllers())));
        using var client = server.CreateClient();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/grid/get-all", content);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}

[ApiController]
[Route("grid")]
public class GridSearchTestController : ControllerBase
{
    [HttpPost("get-all")]
    public IActionResult GetAll([FromBody] GridSearchModelVM<Guid, object> model)
    {
        return model.SortId is null && model.DynamicField is null ? NoContent() : BadRequest();
    }
}

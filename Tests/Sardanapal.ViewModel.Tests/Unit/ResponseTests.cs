using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Sardanapal.Localization;
using Sardanapal.Share.Exceptions;
using Sardanapal.ViewModel.Response;
using Xunit;

namespace Sardanapal.ViewModel.Tests.Unit;

public class ResponseTests
{
    private static ILogger Logger() => Substitute.For<ILogger>();

    [Fact]
    public void Constructor_ShouldDefaultServiceNameToDefault()
    {
        // Act
        IResponse<int> response = new Response<int>(Logger());

        // Assert
        response.ServiceName.Should().Be("Default");
    }

    [Fact]
    public void Constructor_ShouldUseProvidedServiceNameAndOperationType()
    {
        // Act
        IResponse<int> response = new Response<int>("Orders", OperationType.Add, Logger());

        // Assert
        response.ServiceName.Should().Be("Orders");
        response.OperationType.Should().Be(OperationType.Add);
    }

    [Fact]
    public void IsSuccess_ShouldBeTrue_WhenStatusCodeIsSucceeded()
    {
        // Arrange
        IResponse<int> response = new Response<int>(Logger());

        // Act
        response.Set(StatusCode.Succeeded);

        // Assert
        response.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void IsSuccess_ShouldBeFalse_WhenStatusCodeIsNotSucceeded()
    {
        // Arrange
        IResponse<int> response = new Response<int>(Logger());

        // Act
        response.Set(StatusCode.Failed);

        // Assert
        response.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Set_WithStatusCodeAndData_ShouldAssignBoth()
    {
        // Arrange
        IResponse<int> response = new Response<int>(Logger());

        // Act
        response.Set(StatusCode.Succeeded, 42);

        // Assert
        response.StatusCode.Should().Be(StatusCode.Succeeded);
        ((IResponse<int>)response).Data.Should().Be(42);
    }

    [Fact]
    public void Set_WithException_ShouldCaptureHierarchicalMessages()
    {
        // Arrange
        IResponse<int> response = new Response<int>(Logger());
        var exception = new InvalidOperationException("kaboom", new ArgumentException("root"));

        // Act
        response.Set(StatusCode.Exception, exception);

        // Assert
        response.StatusCode.Should().Be(StatusCode.Exception);
        response.DeveloperMessages.Should().HaveCount(2);
        response.DeveloperMessages.Should().Contain(m => m.Contains("kaboom"));
        response.DeveloperMessages.Should().Contain(m => m.Contains("root"));
    }

    [Fact]
    public void Fill_ShouldRunBodyAndPreserveSuccess()
    {
        // Arrange
        IResponse<int> response = new Response<int>("Srv", OperationType.Function, Logger());

        // Act
        IResponse<int> result = response.Fill(() => response.Set(StatusCode.Succeeded, 7));

        // Assert
        result.Should().BeSameAs(response);
        result.StatusCode.Should().Be(StatusCode.Succeeded);
        result.Data.Should().Be(7);
    }

    [Fact]
    public async Task FillAsync_ShouldMapExceptionToExceptionStatus()
    {
        // Arrange
        IResponse<int> response = new Response<int>("Srv", OperationType.Function, Logger());

        // Act
        IResponse<int> result = await response.FillAsync(() => throw new InvalidOperationException("fail"));

        // Assert
        result.StatusCode.Should().Be(StatusCode.Exception);
        result.DeveloperMessages.Should().NotBeEmpty();
        result.UserMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task FillAsync_ShouldMapOperationCanceledToCanceledStatus()
    {
        // Arrange
        IResponse<int> response = new Response<int>("Srv", OperationType.Function, Logger());

        // Act
        IResponse<int> result = await response.FillAsync(() => throw new OperationCanceledException());

        // Assert
        result.StatusCode.Should().Be(StatusCode.Canceled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fill_ShouldMapDataConflictToConflictStatus(bool asyncFill)
    {
        IResponse<bool> response = new Response<bool>("Srv", OperationType.Edit, Logger());
        SdDataConflictException exception = new("Stale version");

        if (asyncFill)
        {
            await response.FillAsync(() => throw exception);
        }
        else
        {
            response.Fill(() => throw exception);
        }

        Assert.False(response.IsSuccess);
        Assert.Equal(StatusCode.Conflict, response.StatusCode);
        Assert.Equal((byte)8, (byte)response.StatusCode);
        Assert.Equal(OperationType.Edit, response.OperationType);
        Assert.Equal(Messages.DataConflict, response.UserMessage);
        Assert.Contains(response.DeveloperMessages, message => message.Contains("Stale version"));

        IResponse<int> converted = new Response<int>(Logger());
        response.ConvertTo<int>(converted);
        Assert.Equal(StatusCode.Conflict, converted.StatusCode);
        Assert.Equal(response.UserMessage, converted.UserMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fill_ShouldRunCustomErrorHandlerAndPreserveConflictStatus(bool asyncFill)
    {
        IResponse<bool> response = new Response<bool>(Logger());
        SdDataConflictException exception = new("Stale version");
        Exception? caught = null;

        if (asyncFill)
        {
            await response.FillAsync(() => throw exception, ex =>
            {
                caught = ex;
                return Task.CompletedTask;
            });
        }
        else
        {
            response.Fill(() => throw exception, ex => caught = ex);
        }

        Assert.Same(exception, caught);
        Assert.Equal(StatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public void ConvertTo_ShouldCopyAllFieldsToTarget()
    {
        // Arrange
        IResponse<int> source = new Response<int>("Src", OperationType.Edit, Logger());
        source.Set(StatusCode.NotExists, new[] { "missing" }, "not found");
        IResponse<int> target = new Response<int>(Logger());

        // Act
        source.ConvertTo<IResponse>(target);

        // Assert
        target.StatusCode.Should().Be(StatusCode.NotExists);
        target.ServiceName.Should().Be("Src");
        target.OperationType.Should().Be(OperationType.Edit);
        target.DeveloperMessages.Should().BeEquivalentTo(new[] { "missing" });
        target.UserMessage.Should().Be("not found");
    }
}

using System.Globalization;
using FluentAssertions;
using Sardanapal.Localization;
using Xunit;

namespace Sardanapal.Localization.Tests.Unit;

public class ResourceHelperTests
{
    [Fact]
    public void Messages_ShouldProvideNonEmptyCoreStrings()
    {
        Messages.InternalError.Should().NotBeNullOrEmpty();
        Messages.NotExist.Should().NotBeNullOrEmpty();
        Messages.OperationCancelled.Should().NotBeNullOrEmpty();
        Messages.NotFoundByKey.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Messages_ShouldProvideNonEmptyFilterStrings()
    {
        Messages.FilterClauseFieldEmpty.Should().NotBeNullOrEmpty();
        Messages.FilterUnknownField.Should().NotBeNullOrEmpty();
        Messages.FilterFieldNotFilterable.Should().NotBeNullOrEmpty();
        Messages.FilterOperatorNotSupported.Should().NotBeNullOrEmpty();
        Messages.FilterValueNotConvertible.Should().NotBeNullOrEmpty();
        Messages.FilterInItemNotConvertible.Should().NotBeNullOrEmpty();
        Messages.FilterDynamicNoFilterableStringProperty.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Messages_ShouldProvidePersianTranslationsForFilterStrings()
    {
        // Arrange
        CultureInfo originalCulture = Messages.Culture;
        string neutralValue = Messages.FilterClauseFieldEmpty;

        try
        {
            // Act
            Messages.Culture = new CultureInfo("fa-IR");
            string persianValue = Messages.FilterClauseFieldEmpty;

            // Assert
            persianValue.Should().NotBeNullOrEmpty();
            persianValue.Should().NotBe(neutralValue);
            persianValue.Should().Contain("خالی");
        }
        finally
        {
            Messages.Culture = originalCulture;
        }
    }

    [Theory]
    [InlineData("DeleteNotAllowed")]
    [InlineData("DeleteConflict")]
    [InlineData("EditNotAllowed")]
    [InlineData("StateEditNotAllowed")]
    [InlineData("StateTransitionNotAllowed")]
    public void WorkflowMessages_ShouldHaveEnglishAndPersianTranslations(string key)
    {
        string? english = Messages.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("en"));
        string? persian = Messages.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("fa-IR"));
        english.Should().NotBeNullOrWhiteSpace();
        persian.Should().NotBeNullOrWhiteSpace().And.NotBe(english);
    }

    [Theory]
    [InlineData(5)]
    [InlineData("abc")]
    public void CreateNotFoundByKeyMessage_ShouldContainTheKey(object key)
    {
        // Act
        string message = ResourceHelper.CreateNotFoundByKeyMessage(key);

        // Assert
        message.Should().Contain(key.ToString());
    }

    [Fact]
    public void CreateFilterFieldNotFilterableMessage_ShouldInterpolateFieldAndType()
    {
        // Act
        string message = ResourceHelper.CreateFilterFieldNotFilterableMessage("Price", "Product");

        // Assert
        message.Should().Contain("Price");
        message.Should().Contain("Product");
    }

    [Fact]
    public void CreateFilterOperatorNotSupportedMessage_ShouldInterpolateOperatorFieldAndType()
    {
        // Act
        string message = ResourceHelper.CreateFilterOperatorNotSupportedMessage("GreaterThan", "Name", "String");

        // Assert
        message.Should().Contain("GreaterThan");
        message.Should().Contain("Name");
        message.Should().Contain("String");
    }

    [Fact]
    public void CreateRabbitMQMessageHandled_ShouldInterpolateIdAndDate()
    {
        // Act
        string message = ResourceHelper.CreateRabbitMQMessageHandled("42", "2024-01-02");

        // Assert
        message.Should().Contain("42");
        message.Should().Contain("2024-01-02");
    }

    [Fact]
    public void CreateRabbitMQMessagePublished_ShouldInterpolateIdAndDate()
    {
        // Act
        string message = ResourceHelper.CreateRabbitMQMessagePublished("7", "2024-03-04");

        // Assert
        message.Should().Contain("7");
        message.Should().Contain("2024-03-04");
    }
}

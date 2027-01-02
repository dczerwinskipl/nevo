using FluentAssertions;
using FluentAssertions.LanguageExt;
using NEvo.Ddd;
using Shop.Refunds.Domain;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>The rules of a refund on the aggregate alone.</summary>
public sealed class RefundOrderTests
{
    private static readonly Guid ShopId = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

    [Fact]
    public void ApproveRefund_AmountWithinWhatWasPaid_RaisesRefundApproved()
    {
        // Arrange
        var order = RefundOrder.Paid(Guid.NewGuid(), ShopId, 100m);

        // Act
        var result = order.ApproveRefund(40m);

        // Assert
        result.Should().BeRight();
        order.DomainEvents.Should().Equal(new IDomainEvent[] { new RefundApproved(ShopId, order.Id, 40m) });
    }

    [Theory]
    [InlineData(0, "refund.invalid-amount")]
    [InlineData(101, "refund.more-than-paid")]
    public void ApproveRefund_AmountOutsideWhatWasPaid_IsRefusedAndRaisesNothing(int amount, string code)
    {
        // Arrange
        var order = RefundOrder.Paid(Guid.NewGuid(), ShopId, 100m);

        // Act
        var result = order.ApproveRefund(amount);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be(code);
        order.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ApproveRefund_AlreadyApproved_IsRefused()
    {
        // Arrange
        var order = RefundOrder.Paid(Guid.NewGuid(), ShopId, 100m);
        order.ApproveRefund(40m).Should().BeRight();

        // Act
        var result = order.ApproveRefund(10m);

        // Assert
        result.Should().BeLeft().Which.Code.Should().Be("refund.already-approved");
    }
}

using System.Text.Json;
using Sandbox.Common.Dsl;

namespace Sandbox.Common.Tests;

public class OrderIdTests
{
    private sealed record BaseHolder(OrderId OrderId);

    private sealed record PurchaseHolder(PurchaseOrderId OrderId);

    public static TheoryData<OrderId, string> OrderIds => new()
    {
        { new PurchaseOrderId("order1"), """{"OrderId":{"$type":"PurchaseOrderId","Value":"order1"}}""" },
        { new TransferOrderId("order1"), """{"OrderId":{"$type":"TransferOrderId","Value":"order1"}}""" },
    };

    [Theory, MemberData(nameof(OrderIds))]
    public void Serialize_AsBaseType_WritesDiscriminator(OrderId orderId, string expectedJson)
    {
        Assert.Equal(expectedJson, JsonSerializer.Serialize(new BaseHolder(orderId)));
    }

    [Theory, MemberData(nameof(OrderIds))]
    public void Deserialize_AsBaseType_RestoresSubtype(OrderId orderId, string json)
    {
        var holder = JsonSerializer.Deserialize<BaseHolder>(json)!;

        Assert.IsType(orderId.GetType(), holder.OrderId);
        Assert.Equal(orderId, holder.OrderId);
    }

    [Fact]
    public void Deserialize_DiscriminatorNotFirst_RestoresSubtypeWhenOutOfOrderMetadataIsAllowed()
    {
        // JSONB reorders keys, so the discriminator may come after the value.
        var json = """{"OrderId":{"Value":"order1","$type":"TransferOrderId"}}""";
        var options = new JsonSerializerOptions { AllowOutOfOrderMetadataProperties = true };

        var holder = JsonSerializer.Deserialize<BaseHolder>(json, options)!;

        Assert.Equal(new TransferOrderId("order1"), holder.OrderId);
    }

    [Fact]
    public void Serialize_AsSubtype_WritesNoDiscriminator()
    {
        var json = JsonSerializer.Serialize(new PurchaseHolder(new PurchaseOrderId("order1")));

        Assert.Equal("""{"OrderId":{"Value":"order1"}}""", json);
        Assert.Equal(new PurchaseOrderId("order1"), JsonSerializer.Deserialize<PurchaseHolder>(json)!.OrderId);
    }

    [Fact]
    public void Equals_SameValueOfDifferentKinds_AreNotEqual()
    {
        Assert.NotEqual<OrderId>(new PurchaseOrderId("order1"), new TransferOrderId("order1"));
    }
}

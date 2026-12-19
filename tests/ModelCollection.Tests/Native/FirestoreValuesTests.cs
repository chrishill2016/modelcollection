using System.Text.Json;
using ModelCollection.Native.Firebase;

namespace ModelCollection.Tests.Native;

public class FirestoreValuesTests
{
    [Fact]
    public void Whole_numbers_are_integers_and_others_doubles_like_the_js_sdk()
    {
        var fields = FirestoreValues.ToFields(new { year = 1965, price = 12.5m, round = 20m, name = "Mini", box = true, none = (string?)null });

        Assert.Equal("1965", fields["year"]!["integerValue"]!.GetValue<string>());
        Assert.Equal(12.5, fields["price"]!["doubleValue"]!.GetValue<double>());
        Assert.Equal("20", fields["round"]!["integerValue"]!.GetValue<string>());
        Assert.Equal("Mini", fields["name"]!["stringValue"]!.GetValue<string>());
        Assert.True(fields["box"]!["booleanValue"]!.GetValue<bool>());
        Assert.True(fields["none"]!.AsObject().ContainsKey("nullValue"));
    }

    [Fact]
    public void A_car_survives_a_round_trip()
    {
        var car = TestData.Car(id: "a") with
        {
            Year = 1965,
            PurchasePrice = 12.5m,
            EstimatedValue = 30m,
            PurchaseDate = new DateOnly(2024, 3, 1),
            Tags = ["Rally", "Gift"],
            PhotoOrder = ["p2", "p1"],
            Condition = CarCondition.NearMint,
        };

        var fields = FirestoreValues.ToFields(car);
        var back = FirestoreValues.FromFields<ModelCar>(JsonSerializer.SerializeToElement(fields));

        Assert.Equal(car, back);
    }

    [Fact]
    public void Timestamps_read_as_epoch_milliseconds()
    {
        var value = JsonSerializer.SerializeToElement(new { timestampValue = "2026-05-01T10:00:00.123456Z" });

        Assert.Equal(DateTimeOffset.Parse("2026-05-01T10:00:00.123Z").ToUnixTimeMilliseconds(), FirestoreValues.FromValue(value)!.GetValue<long>());
        Assert.Equal("1970-01-01T00:00:01.500Z", FirestoreValues.Timestamp(1500));
    }
}

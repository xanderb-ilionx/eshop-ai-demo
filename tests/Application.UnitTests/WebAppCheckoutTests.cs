using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using eShop.Basket.API.Grpc;
using eShop.WebApp.Services;
using eShop.WebAppComponents.Services;
using Grpc.Core;
using Microsoft.AspNetCore.Components.Authorization;
using NSubstitute;

namespace eShop.Application.UnitTests;

[TestClass]
public class WebAppCheckoutTests
{
    [TestMethod]
    public async Task CheckoutSendsTheDeliveryInstructionToOrdering()
    {
        var ordering = new CapturingHandler();
        var basketState = CreateBasketState(ordering);

        await basketState.CheckoutAsync(ValidCheckoutInfo("Leave it with the neighbours at number 12"));

        Assert.AreEqual("Leave it with the neighbours at number 12", ordering.DeliveryInstruction().GetString());
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    public async Task CheckoutWithoutAnInstructionSendsNone(string? instruction)
    {
        var ordering = new CapturingHandler();
        var basketState = CreateBasketState(ordering);

        await basketState.CheckoutAsync(ValidCheckoutInfo(instruction));

        Assert.IsNotNull(ordering.Body, "the order was not sent");
        Assert.AreEqual(JsonValueKind.Null, ordering.DeliveryInstruction().ValueKind);
    }

    [TestMethod]
    public void AnInstructionOf201CharactersFailsValidationOnTheField()
    {
        var results = Validate(ValidCheckoutInfo(new string('a', 201)));

        Assert.HasCount(1, results);
        Assert.AreSequenceEqual(new[] { nameof(BasketCheckoutInfo.DeliveryInstruction) }, results[0].MemberNames.ToArray());
    }

    [TestMethod]
    public void AnInstructionOf200CharactersIsValid()
    {
        Assert.IsEmpty(Validate(ValidCheckoutInfo(new string('a', 200))));
    }

    // A browser submits a line break in a form as CR LF.
    [TestMethod]
    [DataRow("Ring twice\r\nThen try number 12", "Ring twice\nThen try number 12")]
    [DataRow("  Ring twice  ", "Ring twice")]
    public async Task CheckoutKeepsLineBreaksAndRemovesSurroundingWhitespace(string entered, string sent)
    {
        var ordering = new CapturingHandler();
        var basketState = CreateBasketState(ordering);

        await basketState.CheckoutAsync(ValidCheckoutInfo(entered));

        Assert.AreEqual(sent, ordering.DeliveryInstruction().GetString());
    }

    [TestMethod]
    public void WhitespaceAroundTheInstructionDoesNotCount()
    {
        Assert.IsEmpty(Validate(ValidCheckoutInfo("  Ring twice  " + new string(' ', 195))));
    }

    [TestMethod]
    [DataRow(199, 0)]
    [DataRow(200, 1)]
    public void ALineBreakCountsAsOneCharacter(int otherCharacters, int errors)
    {
        Assert.HasCount(errors, Validate(ValidCheckoutInfo("a\r\n" + new string('b', otherCharacters - 1))));
    }

    private static List<ValidationResult> Validate(BasketCheckoutInfo info)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(info, new ValidationContext(info), results, validateAllProperties: true);
        return results;
    }

    private static BasketCheckoutInfo ValidCheckoutInfo(string? deliveryInstruction) => new()
    {
        Street = "15703 NE 61st Ct",
        City = "Redmond",
        State = "WA",
        Country = "U.S.",
        ZipCode = "98052",
        DeliveryInstruction = deliveryInstruction,
        RequestId = Guid.Parse("7b0c5f8e-3d6a-4b6e-9a51-2f1f3c1d2e4a"),
    };

    private static BasketState CreateBasketState(CapturingHandler ordering)
    {
        var basketClient = Substitute.For<Basket.API.Grpc.Basket.BasketClient>();
        basketClient.GetBasketAsync(Arg.Any<GetBasketRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(UnaryCall(new CustomerBasketResponse()));
        basketClient.DeleteBasketAsync(Arg.Any<DeleteBasketRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(UnaryCall(new DeleteBasketResponse()));

        var authentication = Substitute.For<AuthenticationStateProvider>();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "buyer-1"), new Claim("name", "Alice")], "test"));
        authentication.GetAuthenticationStateAsync().Returns(new AuthenticationState(user));

        var catalogClient = new HttpClient(new CapturingHandler()) { BaseAddress = new Uri("http://catalog") };
        var orderingClient = new HttpClient(ordering) { BaseAddress = new Uri("http://ordering") };

        return new BasketState(
            new BasketService(basketClient),
            new CatalogService(catalogClient),
            new OrderingService(orderingClient),
            authentication);
    }

    private static AsyncUnaryCall<T> UnaryCall<T>(T response) => new(
        Task.FromResult(response),
        Task.FromResult(new Metadata()),
        () => Status.DefaultSuccess,
        () => new Metadata(),
        () => { });

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        public JsonElement DeliveryInstruction()
        {
            Assert.IsNotNull(Body, "the order was not sent");
            return JsonDocument.Parse(Body).RootElement.GetProperty("deliveryInstruction");
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}

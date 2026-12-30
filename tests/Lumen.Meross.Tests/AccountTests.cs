using Lumen.Core;

namespace Lumen.Meross.Tests;

public class AccountTests
{
    [Fact]
    public void SigningMatchesTheProtocol()
    {
        // The standard published MD5 example.
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", MerossSigning.Md5Hex("abc"));
        Assert.Equal(MerossSigning.Md5Hex("23x17ahWarFH6w291700000000000NONCEe30="), MerossSigning.SignHttp(1700000000000, "NONCE", "e30="));
        Assert.Equal(MerossSigning.Md5Hex("idkey1700000000"), MerossSigning.SignMessage("id", "key", 1700000000));
        Assert.Equal(MerossSigning.Md5Hex("42key"), MerossSigning.MqttPassword("42", "key"));
        Assert.Matches("^[A-Z0-9]{16}$", MerossSigning.NewNonce());
    }

    [Theory]
    [InlineData(1004, SignInResult.WrongDetails)]
    [InlineData(1002, SignInResult.WrongDetails)]
    [InlineData(1033, SignInResult.CodeNeeded)]
    [InlineData(1032, SignInResult.WrongCode)]
    [InlineData(1301, SignInResult.NoConnection)]
    public async Task SignInReportsEachProblem(int status, SignInResult expected)
    {
        await using var setup = new Setup();
        setup.Web.SignIn = (_, _) => FakeWeb.Status(status);

        Assert.Equal(expected, await setup.Account.SignInAsync("someone@example.com", "x"));
        Assert.False(setup.Account.IsSignedIn);
        Assert.Empty(setup.Secrets.Items);
        Assert.Equal(1, setup.Web.Count("/v1/Auth/signIn"));
    }

    [Fact]
    public async Task SignInWithoutInternetSaysSo()
    {
        await using var setup = new Setup();
        setup.Web.Offline = true;
        Assert.Equal(SignInResult.NoConnection, await setup.Account.SignInAsync("someone@example.com", "x"));
    }

    [Fact]
    public async Task CodeIsSentOnlyWhenGiven()
    {
        await using var setup = new Setup();
        setup.Web.SignIn = (_, details) => (string?)details["mfaCode"] == "123456"
            ? FakeWeb.SignedIn("https://iotx-ap.meross.com")
            : FakeWeb.Status(details["mfaCode"] is null ? 1033 : 1032);

        Assert.Equal(SignInResult.CodeNeeded, await setup.Account.SignInAsync("someone@example.com", "x"));
        Assert.Equal(SignInResult.WrongCode, await setup.Account.SignInAsync("someone@example.com", "x", "000000"));
        Assert.Equal(SignInResult.Success, await setup.Account.SignInAsync("someone@example.com", "x", "123456"));
    }

    [Fact]
    public async Task FollowsOneRegionChangeAndRemembersIt()
    {
        await using var setup = new Setup();
        setup.Web.SignIn = (uri, _) => uri.Host == "iotx-eu.meross.com"
            ? FakeWeb.SignedIn("https://iotx-eu.meross.com")
            : """{"apiStatus":1030,"data":{"domain":"https://iotx-eu.meross.com","mqttDomain":"mqtt-eu.meross.com"}}""";

        Assert.Equal(SignInResult.Success, await setup.Account.SignInAsync("someone@example.com", "x"));
        Assert.Equal("https://iotx-eu.meross.com", setup.Account.Session!.ApiBase);
    }

    [Theory]
    [InlineData("https://iotx-ap.meross.com")] // Would go round for ever.
    [InlineData("https://meross.com.example.org")] // Not Meross.
    public async Task BadRegionChangeStops(string domain)
    {
        await using var setup = new Setup();
        setup.Web.SignIn = (_, _) => $$$"""{"apiStatus":1030,"data":{"domain":"{{{domain}}}"}}""";

        Assert.Equal(SignInResult.NoConnection, await setup.Account.SignInAsync("someone@example.com", "x"));
        Assert.InRange(setup.Web.Count("/v1/Auth/signIn"), 1, 2);
        Assert.All(setup.Web.Requests, r => Assert.Equal("iotx-ap.meross.com", r.Host));
    }

    [Fact]
    public async Task SavedSignInIsRestoredWithoutThePassword()
    {
        await using var first = new Setup();
        await first.ReadyAsync();
        Assert.Equal(2, first.Secrets.Items.Count);
        Assert.All(first.Secrets.Items.Values, value => Assert.DoesNotContain("not-a-real-password", value));

        await using var second = new Setup("a");
        foreach (var saved in first.Secrets.Items) second.Secrets.Write(saved.Key, saved.Value);
        Assert.True(await second.Account.RestoreAsync());
        await Setup.UntilAsync(() => second.Service.Status == ConnectionStatus.Connected);
        Assert.Equal(0, second.Web.Count("/v1/Auth/signIn"));
    }

    [Fact]
    public async Task ExpiredSavedSignInIsForgottenAndNeverRetried()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();

        await using var later = new Setup("a");
        foreach (var saved in setup.Secrets.Items) later.Secrets.Write(saved.Key, saved.Value);
        later.Web.Expired = true;
        Assert.False(await later.Account.RestoreAsync());
        Assert.Equal(ConnectionStatus.SignedOut, later.Service.Status);
        Assert.Empty(later.Secrets.Items);
        Assert.Equal(0, later.Web.Count("/v1/Auth/signIn"));
    }

    [Fact]
    public async Task ExpiryWhileRunningSignsOut()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        setup.Web.Expired = true;
        setup.Cloud.NextConnects.Enqueue(LinkResult.Refused);
        setup.Cloud.Drop();

        await Setup.UntilAsync(() => setup.Service.Status == ConnectionStatus.SignedOut);
        Assert.False(setup.Account.IsSignedIn);
        Assert.Equal(1, setup.Web.Count("/v1/Auth/signIn"));
    }

    [Fact]
    public async Task SignOutForgetsEverythingEvenOffline()
    {
        await using var setup = new Setup("a");
        await setup.ReadyAsync();
        setup.Web.Offline = true;
        await setup.Account.SignOutAsync();

        Assert.False(setup.Account.IsSignedIn);
        Assert.Empty(setup.Secrets.Items);
        Assert.Equal(ConnectionStatus.SignedOut, setup.Service.Status);
    }

    [Fact]
    public async Task SecretsNeverAppearInText()
    {
        await using var setup = new Setup();
        await setup.ReadyAsync();
        Assert.Equal("MerossSession", setup.Account.Session!.ToString());
        foreach (var problem in Enum.GetValues<MerossProblem>())
        {
            var text = new MerossException(problem).ToString();
            Assert.DoesNotContain(FakeWeb.Token, text);
            Assert.DoesNotContain(FakeWeb.Key, text);
        }
    }
}

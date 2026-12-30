using Lumen.Core;
using Lumen.Tapo;

namespace Lumen.Tapo.Tests;

public sealed class ConnectionTests
{
    [Fact]
    public async Task SignsInToFoundBulbsAndSavesNoAddressOrPassword()
    {
        var store = new Store();
        IReadOnlyList<TapoFound> found = [BulbServiceTests.Found("192.168.1.42")];
        await using var connection = Make(store, () => found);
        Assert.Null(await connection.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        Assert.Equal(1, connection.LightCount);
        Assert.DoesNotContain("192.168", store.Value!);
        Assert.DoesNotContain("fixture-password", store.Value!);

        // After a restart it is found by identity, wherever it now is.
        found = [BulbServiceTests.Found("192.168.1.77")];
        await using var restarted = Make(store, () => found);
        Assert.Equal(1, restarted.LightCount);
        Assert.True((await restarted.Bulbs.GetStatusAsync("test-bulb")).IsReachable);

        // Searching again while it is switched off keeps it.
        found = [BulbServiceTests.Found("192.168.1.43", "second")];
        Assert.Null(await restarted.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        Assert.Equal(2, restarted.LightCount);
    }

    [Fact]
    public async Task SaysWhatToDoWhenNothingCanBeConnected()
    {
        var store = new Store();
        IReadOnlyList<TapoFound> found = [];
        var client = new BulbServiceTests.FakeClient { Fail = true };
        await using var connection = new TapoConnection(store, _ => Task.FromResult(found), (_, _) => client);
        Assert.Contains("same Wi-Fi", await connection.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        found = [BulbServiceTests.Found("192.168.1.42", scheme: "TPAP")];
        Assert.Contains("Third-Party Compatibility", await connection.ConfigureAsync("fixture@example.invalid", "fixture-password"));
        found = [BulbServiceTests.Found("192.168.1.42")];
        Assert.Contains("email and password", await connection.ConfigureAsync("fixture@example.invalid", "wrong"));
        Assert.Null(store.Value);
    }

    private static TapoConnection Make(Store store, Func<IReadOnlyList<TapoFound>> found) =>
        new(store, _ => Task.FromResult(found()),
            (light, _) => new BulbServiceTests.FakeClient { Id = light.Id == "seen" ? "test-bulb" : "second-bulb" });

    private sealed class Store : ISecretStore
    {
        public string? Value;
        public string? Read(string name) => Value;
        public void Write(string name, string value) => Value = value;
        public void Delete(string name) => Value = null;
    }
}

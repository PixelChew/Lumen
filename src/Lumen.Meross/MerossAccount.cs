using System.Text.Json;
using Lumen.Core;

namespace Lumen.Meross;

/// <summary>Signs in and out, and keeps the token and email (never the password) in the secret store.</summary>
internal sealed class MerossAccount(MerossHttpApi api, ISecretStore secrets) : IBulbAccount
{
    internal const string SecretName = "meross-session";
    internal const string EmailName = "meross-email";
    private static readonly TimeSpan SignOutLimit = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly Lock _gate = new();
    private MerossSession? _session;

    /// <summary>Raised with the new sign in, or null once signed out or expired.</summary>
    internal event Action<MerossSession?>? SessionChanged;

    internal MerossHttpApi Api => api;

    internal MerossSession? Session
    {
        get { lock (_gate) return _session; }
    }

    public bool IsSignedIn => Session is not null;
    public string? Email => IsSignedIn ? secrets.Read(EmailName) : null;

    public async Task<SignInResult> SignInAsync(string email, string password, string? code = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);

        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (result, session) = await api.SignInAsync(email, password, code, ct).ConfigureAwait(false);
            if (result != SignInResult.Success || session is null) return result;

            var previous = Session;
            secrets.Write(EmailName, email.Trim());
            secrets.Write(SecretName, JsonSerializer.Serialize(session, MerossJson.Default.MerossSession));
            Change(session);
            // Meross limits how many sign ins can be open, so give the old one back.
            if (previous is not null) await ReleaseAsync(previous, ct).ConfigureAwait(false);
            return SignInResult.Success;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>
    /// True if there is a saved sign in that Meross has not turned down. With no internet it is
    /// still true, and the bulbs connect once the internet is back.
    /// </summary>
    public async Task<bool> RestoreAsync(CancellationToken ct = default)
    {
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsSignedIn) return true;
            if (ReadSaved() is not { } saved) return false;
            try
            {
                await api.CheckAsync(saved, ct).ConfigureAwait(false);
            }
            catch (MerossException e) when (e.Problem == MerossProblem.SignInExpired)
            {
                secrets.Delete(SecretName);
                secrets.Delete(EmailName);
                Log.Warning("Meross", "The saved sign in has expired");
                return false;
            }
            catch (MerossException e)
            {
                Log.Warning("Meross", "Could not check the saved sign in. Keeping it", e);
                // Offline or busy. Keep the sign in and let the bulb service retry.
            }
            Change(saved);
            return true;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var session = Session ?? ReadSaved();
            secrets.Delete(SecretName);
            secrets.Delete(EmailName);
            Change(null);
            if (session is not null) await ReleaseAsync(session, ct).ConfigureAwait(false);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>Called when Meross turns the token down. Never signs in again by itself.</summary>
    internal void Expire(MerossSession expired)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_session, expired)) return;
            _session = null;
            secrets.Delete(SecretName);
            secrets.Delete(EmailName);
        }
        Log.Warning("Meross", "The sign in has expired");
        SessionChanged?.Invoke(null);
    }

    private void Change(MerossSession? session)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_session, session)) return;
            _session = session;
        }
        SessionChanged?.Invoke(session);
    }

    private MerossSession? ReadSaved()
    {
        if (secrets.Read(SecretName) is not { Length: > 0 } text) return null;
        try
        {
            var saved = JsonSerializer.Deserialize(text, MerossJson.Default.MerossSession);
            if (saved is not null && MerossAddress.HttpBase(saved.ApiBase) == saved.ApiBase) return saved;
        }
        // Damaged. Treat it as signed out.
        catch (JsonException) { Log.Warning("Meross", "The saved sign in was damaged"); }
        secrets.Delete(SecretName);
        return null;
    }

    /// <summary>Tells Meross to cancel a token. This Surface has already forgotten it, so a failure is fine.</summary>
    private async Task ReleaseAsync(MerossSession session, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(SignOutLimit);
        try { await api.SignOutAsync(session, limit.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is MerossException or OperationCanceledException)
        {
            Log.Info("Meross", "Could not cancel the old sign in");
        }
    }
}

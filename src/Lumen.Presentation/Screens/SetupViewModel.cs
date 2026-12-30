using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

public enum SetupStep { Welcome, SignIn, NoLights, Choose, Group, Weather, Restored }

/// <summary>Why the setup pages are open. Settings reuses some of them.</summary>
public enum SetupReason { First, SignInAgain, Lights, Place }

/// <summary>One bulb on Choose lights.</summary>
public sealed partial class BulbChoice : ObservableObject
{
    private readonly SetupViewModel _owner;

    internal BulbChoice(SetupViewModel owner, string id, string name, bool isChosen)
    {
        (_owner, Id, Name) = (owner, id, name);
        IsChosen = isChosen;
    }

    public string Id { get; }
    public string ProviderName => _owner.ShowProviderNames ? LightingProviderSummary.NameForBulb(Id) : "";
    public string SelectionLabel => ProviderName.Length == 0 ? Name : $"{Name}, {ProviderName}";
    /// <summary>Changed by typing in the box.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectionLabel))] public partial string Name { get; set; }
    [ObservableProperty] public partial bool IsChosen { get; set; }
    [ObservableProperty] public partial LightAppearance Icon { get; internal set; } = LightAppearance.Off;

    partial void OnIsChosenChanged(bool value) => _owner.RefreshButtons();
    /// <summary>From a tick box.</summary>
    public void SetChosen(bool? value) => IsChosen = value == true;
    public void Blink() => _owner.Blink(Id);
}

/// <summary>One light or group on Group bulbs.</summary>
public sealed partial class GroupChoice : ObservableObject
{
    private readonly SetupViewModel _owner;

    internal GroupChoice(SetupViewModel owner, string id, string name, IReadOnlyList<string> bulbIds)
    {
        (_owner, Id, Name, BulbIds) = (owner, id, name, bulbIds);
    }

    public string Id { get; }
    public IReadOnlyList<string> BulbIds { get; }
    public bool IsGroup => BulbIds.Count > 1;
    public string CountText => IsGroup ? $"{BulbIds.Count} lights" : "";
    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial bool IsTicked { get; set; }
    [ObservableProperty] public partial LightAppearance Icon { get; internal set; } = LightAppearance.Off;

    partial void OnIsTickedChanged(bool value) => _owner.RefreshButtons();
    /// <summary>From a tick box.</summary>
    public void SetTicked(bool? value) => IsTicked = value == true;
    public void Ungroup() => _owner.Ungroup(this);
}

/// <summary>First-time setup. Nothing is saved until the last step.</summary>
public sealed partial class SetupViewModel : ObservableObject
{
    /// <summary>The name of a place that came from this device and not from a town.</summary>
    public const string MyLocation = "My location";

    private static readonly SetupStep[] Dots = [SetupStep.SignIn, SetupStep.Choose, SetupStep.Group, SetupStep.Weather];

    private readonly AppServices _services;
    private readonly IUiThread _ui;
    private readonly LightsController _lights;
    private readonly Settings _before;
    private readonly Action<Settings?> _finish;
    private readonly Func<string, Task<BackupResult>>? _restore;
    private bool _isRestoring;
    private readonly CancellationTokenSource _stop = new();
    private int _search;
    private Place? _place;

    /// <param name="finish">Called once, with the new settings, or null when nothing was changed.</param>
    internal SetupViewModel(SetupReason reason, AppServices services, IUiThread ui, LightsController lights, Settings settings, Action<Settings?> finish,
        Func<string, Task<BackupResult>>? restore = null)
    {
        (Reason, _services, _ui, _lights, _before, _finish, _restore) = (reason, services, ui, lights, settings, finish, restore);
        ShowPlace(settings.PlaceName ?? "", "");
        lights.Changed += RefreshLooks;
        Step = reason switch
        {
            SetupReason.First => SetupStep.Welcome,
            SetupReason.SignInAgain => SetupStep.SignIn,
            SetupReason.Lights => SetupStep.Choose,
            _ => SetupStep.Weather,
        };
        if (reason == SetupReason.Lights) _ = FindLightsAsync();
        RefreshButtons();
    }

    public SetupReason Reason { get; private set; }
    internal bool ShowProviderNames => _services.Bulbs is CompositeBulbService;
    public string NoLightsText => ShowProviderNames
        ? "Check the lighting provider connections and add lights in their brand apps, then try again"
        : "Add your lights in the Meross app, then try again";
    public ObservableCollection<BulbChoice> Bulbs { get; } = [];
    public ObservableCollection<GroupChoice> Groups { get; } = [];

    [ObservableProperty] public partial SetupStep Step { get; private set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }
    /// <summary>What went wrong, in a few words.</summary>
    [ObservableProperty] public partial string Problem { get; private set; } = "";
    /// <summary>Meross wants the six numbers from the sign-in app.</summary>
    [ObservableProperty] public partial bool NeedsCode { get; private set; }
    [ObservableProperty] public partial bool CanGoNext { get; private set; }
    [ObservableProperty] public partial bool CanGroup { get; private set; }
    [ObservableProperty] public partial string GroupText { get; private set; } = "";
    [ObservableProperty] public partial string PlaceText { get; private set; } = "";
    /// <summary>Says which place will be used, so towns with the same name can be told apart.</summary>
    [ObservableProperty] public partial string PlaceNote { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<Place> Places { get; private set; } = [];
    /// <summary>What was restored and what was left out.</summary>
    [ObservableProperty] public partial string RestoredText { get; private set; } = "";

    public string Title => Step switch
    {
        SetupStep.SignIn => "Sign in to Meross",
        SetupStep.NoLights => "No lights found",
        SetupStep.Choose => "Choose lights",
        SetupStep.Group => "Group lights",
        SetupStep.Weather => "Weather",
        SetupStep.Restored => "Backup restored",
        _ => "Welcome to Lumen",
    };

    public bool CanGoBack => Step is SetupStep.Choose or SetupStep.Group or SetupStep.Weather;
    public bool HasNext => Step is SetupStep.Choose or SetupStep.Group;
    public string NextText => Step == SetupStep.Group && Reason == SetupReason.Lights ? "Done" : "Next";
    public bool HasDots => Reason == SetupReason.First && Step is not (SetupStep.Welcome or SetupStep.Restored);
    /// <summary>Only after signing in, so lights the account does not have can be left out.</summary>
    public bool CanRestore => _restore is not null && Reason == SetupReason.First && Step == SetupStep.Choose;
    public int DotCount => Dots.Length;
    public int Dot => Step == SetupStep.NoLights ? 0 : Math.Max(0, Array.IndexOf(Dots, Step));

    partial void OnStepChanged(SetupStep value)
    {
        Problem = "";
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(NextText));
        OnPropertyChanged(nameof(HasDots));
        OnPropertyChanged(nameof(CanRestore));
        OnPropertyChanged(nameof(Dot));
        RefreshButtons();
    }

    public void Begin()
    {
        if (Step != SetupStep.Welcome) return;
        if (_services.Account.IsSignedIn) _ = FindLightsAsync();
        else Step = SetupStep.SignIn;
    }

    public void Next()
    {
        if (!CanGoNext) return;
        if (Step == SetupStep.Choose)
        {
            MakeGroups();
            Step = SetupStep.Group;
        }
        else if (Step == SetupStep.Group)
        {
            if (Reason == SetupReason.Lights) Finish(Result());
            else Step = SetupStep.Weather;
        }
    }

    public void Back()
    {
        if (_isRestoring) return;
        switch (Step)
        {
            case SetupStep.Choose when Reason == SetupReason.First: Step = SetupStep.SignIn; break;
            case SetupStep.Group: KeepNames(); Step = SetupStep.Choose; break;
            case SetupStep.Weather when Reason == SetupReason.First: Step = SetupStep.Group; break;
            case SetupStep.Choose or SetupStep.Weather: Finish(null); break;
        }
    }

    // ---- Signing in ----

    /// <summary>The password goes straight to the account and is not kept here.</summary>
    public async Task SignInAsync(string email, string password, string code)
    {
        if (IsBusy) return;
        if (email.Trim().Length == 0 || password.Length == 0)
        {
            Problem = "Enter your email and password";
            return;
        }
        if (NeedsCode && code.Trim().Length == 0)
        {
            Problem = "Enter the code from your sign-in app";
            return;
        }
        (IsBusy, Problem) = (true, "");
        SignInResult result;
        try { result = await _services.Account.SignInAsync(email.Trim(), password, NeedsCode ? code.Trim() : null, _stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception) { result = SignInResult.NoConnection; }
        // The result only. Nothing that was typed.
        var said = result switch
        {
            SignInResult.Success => "worked",
            SignInResult.CodeNeeded => "needs a code",
            SignInResult.WrongCode => "wrong code",
            SignInResult.WrongDetails => "wrong details",
            _ => "no connection",
        };
        if (result is SignInResult.Success or SignInResult.CodeNeeded) Log.Info("Setup", $"Sign in: {said}");
        else Log.Warning("Setup", $"Sign in: {said}");
        _ui.Post(() =>
        {
            IsBusy = false;
            switch (result)
            {
                case SignInResult.Success: NeedsCode = false; _ = FindLightsAsync(); break;
                case SignInResult.CodeNeeded: NeedsCode = true; Problem = "Enter the code from your sign-in app"; break;
                case SignInResult.WrongCode: NeedsCode = true; Problem = "That code did not work"; break;
                case SignInResult.WrongDetails: Problem = "That email or password did not work"; break;
                default: Problem = "Could not connect. Try again in a few minutes"; break;
            }
        });
    }

    public void TryAgain() => _ = FindLightsAsync();

    public async Task UseAnotherAccountAsync()
    {
        try { await _services.Account.SignOutAsync(_stop.Token).ConfigureAwait(false); }
        // Signing in again replaces the old account.
        catch (Exception e) { Log.Warning("Setup", "Sign out did not finish", e); }
        _ui.Post(() => Step = SetupStep.SignIn);
    }

    // ---- Restoring a backup ----

    public async Task RestoreBackupAsync(string path)
    {
        if (!CanRestore || IsBusy) return;
        (IsBusy, _isRestoring, Problem) = (true, true, "");
        RefreshButtons();
        BackupResult result;
        try { result = await _restore!(path).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Warning("Setup", "Could not restore backup", e);
            result = new BackupResult(false, "Couldn't restore backup");
        }
        _ui.Post(() =>
        {
            (IsBusy, _isRestoring) = (false, false);
            if (result.Succeeded)
            {
                RestoredText = result.Message;
                Step = SetupStep.Restored;
            }
            else Problem = result.Message;
            RefreshButtons();
        });
    }

    /// <summary>The Done button after restoring. The backup is already saved.</summary>
    public void FinishRestore()
    {
        if (Step == SetupStep.Restored) Finish(null);
    }

    // ---- Choosing lights ----

    private async Task FindLightsAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        IReadOnlyList<Bulb> bulbs;
        try { bulbs = await _services.Bulbs.GetBulbsAsync(_stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Warning("Setup", "Could not look for lights", e);
            bulbs = [];
        }
        Log.Info("Setup", $"Lights found: {bulbs.Count}");
        _ui.Post(() =>
        {
            IsBusy = false;
            if (bulbs.Count == 0)
            {
                if (Reason != SetupReason.Lights || _before.Lights.Count == 0) { Step = SetupStep.NoLights; return; }
                // Settings can still rename and group what is already known while offline.
                bulbs = [.. _before.Lights.SelectMany(l => l.BulbIds).Distinct().Select(id => new Bulb(id, id, "", ""))];
            }
            var used = _before.Lights.SelectMany(l => l.BulbIds).ToHashSet(StringComparer.Ordinal);
            if (Reason == SetupReason.SignInAgain)
            {
                if (bulbs.Any(b => used.Contains(b.Id))) { Finish(null); return; }
                // A different account, so the lights are chosen again.
                Reason = SetupReason.First;
                used.Clear();
            }
            Bulbs.Clear();
            foreach (var bulb in bulbs) Bulbs.Add(new BulbChoice(this, bulb.Id, NameOf(bulb), used.Count == 0 || used.Contains(bulb.Id)));
            Step = SetupStep.Choose;
            RefreshLooks();
            RefreshButtons();
            _ = _lights.ReadAsync(bulbs.Select(b => b.Id));
        });
    }

    private string NameOf(Bulb bulb) =>
        _before.BulbNames.TryGetValue(bulb.Id, out var name) && name.Length > 0 ? name
        : _before.Lights.FirstOrDefault(l => !l.IsGroup && l.BulbIds.Contains(bulb.Id))?.Name ?? bulb.Name;

    internal void Blink(string bulbId) => _ = BlinkAsync(bulbId);

    private async Task BlinkAsync(string bulbId)
    {
        try { await _services.Bulbs.IdentifyAsync(bulbId, _stop.Token).ConfigureAwait(false); }
        // The bulb did not blink, which is its own answer.
        catch (Exception e) { Log.Warning("Setup", $"Could not blink {Log.Bulb(bulbId)}", e); }
    }

    // ---- Grouping ----

    private void MakeGroups()
    {
        var chosen = Bulbs.Where(b => b.IsChosen).ToDictionary(b => b.Id, StringComparer.Ordinal);
        // Going back and forth keeps the groups made so far.
        var earlier = Groups.Count > 0 ? Groups.Select(g => new Light(g.Id, g.Name, g.BulbIds)) : _before.Lights;
        var made = new List<GroupChoice>();
        foreach (var light in earlier)
        {
            var still = light.BulbIds.Where(chosen.ContainsKey).ToList();
            if (still.Count == 0) continue;
            made.Add(still.Count > 1 ? new GroupChoice(this, light.Id, light.Name, still)
                : new GroupChoice(this, light.IsGroup ? still[0] : light.Id, NameFor(still[0]), still));
            foreach (var id in still) chosen.Remove(id);
        }
        made.AddRange(chosen.Keys.Select(id => new GroupChoice(this, id, NameFor(id), [id])));
        Groups.Clear();
        foreach (var group in made) Groups.Add(group);
        RefreshLooks();
    }

    /// <summary>A light renamed here has the same name on Choose lights.</summary>
    private void KeepNames()
    {
        foreach (var one in Groups.Where(g => !g.IsGroup && g.Name.Trim().Length > 0)) Bulbs.First(b => b.Id == one.BulbIds[0]).Name = one.Name.Trim();
    }

    private string NameFor(string bulbId)
    {
        var name = Bulbs.First(b => b.Id == bulbId).Name.Trim();
        return name.Length > 0 ? name : "Light";
    }

    /// <summary>Joins the ticked lights, in the place of the first one.</summary>
    public void Group()
    {
        var ticked = Groups.Where(g => g.IsTicked).ToList();
        if (ticked.Count < 2) return;
        var number = 1;
        while (Groups.Any(g => g.Name == $"Group {number}")) number++;
        var at = Groups.IndexOf(ticked[0]);
        foreach (var one in ticked) Groups.Remove(one);
        Groups.Insert(at, new GroupChoice(this, "group-" + Guid.NewGuid().ToString("N"), $"Group {number}", [.. ticked.SelectMany(g => g.BulbIds)]));
        RefreshLooks();
        RefreshButtons();
    }

    internal void Ungroup(GroupChoice group)
    {
        var at = Groups.IndexOf(group);
        if (at < 0 || !group.IsGroup) return;
        Groups.RemoveAt(at);
        foreach (var id in group.BulbIds) Groups.Insert(at++, new GroupChoice(this, id, NameFor(id), [id]));
        RefreshLooks();
        RefreshButtons();
    }

    internal void RefreshButtons()
    {
        var ticked = Groups.Count(g => g.IsTicked);
        CanGroup = Step == SetupStep.Group && ticked > 1;
        GroupText = $"Group ({ticked})";
        CanGoNext = !_isRestoring && (Step == SetupStep.Group || (Step == SetupStep.Choose && Bulbs.Any(b => b.IsChosen)));
    }

    private void RefreshLooks()
    {
        foreach (var bulb in Bulbs) bulb.Icon = LightAppearance.From(_lights.Look([bulb.Id]));
        foreach (var group in Groups) group.Icon = LightAppearance.From(_lights.Look(group.BulbIds));
    }

    // ---- Weather ----

    public async Task SearchAsync(string text)
    {
        // The box also reports the name that was just put there. That must not undo the choice.
        if (_place is not null && text == PlaceText) return;
        var mine = ++_search;
        _place = null;
        Places = [];
        Problem = PlaceNote = "";
        IReadOnlyList<Place> found;
        try
        {
            // Waits for a gap in the typing.
            await Task.Delay(300, _stop.Token).ConfigureAwait(false);
            if (mine != Volatile.Read(ref _search)) return;
            found = await _services.Places.SearchAsync(text, _stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Warning("Setup", "Could not look up towns", e);
            _ui.Post(() => { if (mine == _search) Problem = "Could not look up towns"; });
            return;
        }
        _ui.Post(() => { if (mine == _search) Places = found; });
    }

    public void Choose(Place place)
    {
        _search++;
        (_place, Problem) = (place, "");
        ShowPlace(place.Name, place.ToString());
    }

    private void ShowPlace(string name, string note) =>
        (PlaceText, PlaceNote) = name == MyLocation ? ("", "Using this device's location. Its name could not be found") : (name, note.Length > 0 ? $"Using {note}" : "");

    public async Task FindMeAsync()
    {
        if (IsBusy) return;
        (IsBusy, Problem) = (true, "");
        Place? place;
        try { place = await _services.Places.FindMeAsync(_stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Warning("Setup", "Could not get this device's location", e);
            place = null;
        }
        _ui.Post(() =>
        {
            IsBusy = false;
            if (place is null)
            {
                Log.Warning("Setup", "Windows did not give a location");
                Problem = "Windows did not give a location. Type a town";
            }
            else Choose(place);
        });
    }

    /// <summary>The Done button on Weather. A town typed but not picked uses the best match.</summary>
    public void FinishWeather(string typed)
    {
        if (_place is null && typed.Trim().Length > 0 && typed.Trim() != _before.PlaceName)
        {
            if (Places.Count == 0) { Problem = "Pick a town from the list"; return; }
            _place = Places[0];
        }
        Finish(Result());
    }

    // ---- Finishing ----

    private Settings Result()
    {
        var result = _before;
        if (Reason != SetupReason.Place)
        {
            KeepNames();
            result = result with
            {
                Lights = [.. Groups.Select(g => new Light(g.Id, g.Name.Trim().Length > 0 ? g.Name.Trim() : "Light", g.BulbIds))],
                BulbNames = Bulbs.Where(b => b.IsChosen).ToDictionary(b => b.Id, b => NameFor(b.Id), StringComparer.Ordinal),
            };
        }
        if (_place is { } p) result = result with { PlaceName = p.Name, Latitude = p.Latitude, Longitude = p.Longitude };
        return result;
    }

    private void Finish(Settings? settings)
    {
        Close();
        _finish(settings);
    }

    internal void Close()
    {
        _lights.Changed -= RefreshLooks;
        _stop.Cancel();
    }
}
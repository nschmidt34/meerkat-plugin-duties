using Meerkat.Abstractions;
using Meerkat.Plugins.Duties.Programs;

namespace Meerkat.Plugins.Duties.Settings;

/// <summary>The settings of the widget, shared by what runs and what is set up.</summary>
public sealed class DutiesSettingsSource
{
    private readonly IWidgetSettingsStore _store;
    private DutiesSettings? _current;

    public DutiesSettingsSource(IWidgetSettingsStore store)
    {
        _store = store;
        store.Reloaded += (_, _) =>
        {
            _current = null;
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Raised when the user changed the items.</summary>
    public event EventHandler? Changed;

    public DutiesSettings Current => _current ??= Complete(_store.Load<DutiesSettings>(DutiesWidget.WidgetId));

    public Duty? Find(string id) => Current.Items.FirstOrDefault(item => item.Id == id);

    /// <summary>Saves what the user changed.</summary>
    public void Edit(Action<DutiesSettings> change)
    {
        Remember(change);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves what the widget learned by itself.</summary>
    public void Remember(Action<DutiesSettings> change)
    {
        var settings = Current;
        change(settings);
        _store.Save(DutiesWidget.WidgetId, settings);
    }

    // A settings file written by hand may say null or leave things out.
    private static DutiesSettings Complete(DutiesSettings settings)
    {
        settings.Items ??= [];
        settings.Checks ??= [];
        settings.Runs ??= [];
        settings.Items.RemoveAll(item => string.IsNullOrEmpty(item?.Id));
        foreach (var item in settings.Items)
        {
            item.Name ??= string.Empty;
            item.MaxAge ??= new(7, TimeUnit.Days);
            item.WarnAhead ??= new(1, TimeUnit.Days);
            Complete(item.Check);
            Complete(item.Run);
        }

        return settings;
    }

    private static void Complete(CommandSpec? command)
    {
        if (command is not null)
        {
            command.Program ??= string.Empty;
            command.Arguments ??= [];
            command.Arguments.RemoveAll(argument => argument is null);
        }
    }
}

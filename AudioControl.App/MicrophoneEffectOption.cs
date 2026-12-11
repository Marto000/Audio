using System.ComponentModel;

namespace AudioControl.App;

internal sealed class MicrophoneEffectOption(Func<string> label, Func<bool> enabled, Action<bool> update,
    IReadOnlyList<MicrophoneParameter> parameters, bool parametersAlwaysVisible = false) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Label => label();
    public IReadOnlyList<MicrophoneParameter> Parameters => parameters;
    public bool ShowParameters => Enabled || Parameters.Count > 0 && parametersAlwaysVisible;
    public bool Enabled
    {
        get => enabled();
        set
        {
            if (value == enabled())
                return;
            update(value);
            Refresh();
        }
    }

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new(null));
        foreach (var parameter in parameters)
            parameter.Refresh();
    }
}

internal sealed class MicrophoneParameter(Func<string> label, Func<string> valueFormat,
    Func<double> read, Action<double> update, double minimum, double maximum, double step) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Label => label();
    public string DisplayValue => string.Format(valueFormat(), Value);
    public double Minimum => minimum;
    public double Maximum => maximum;
    public double Step => step;
    public double Value
    {
        get => read();
        set
        {
            if (value == read())
                return;
            update(value);
            Refresh();
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new(null));
}

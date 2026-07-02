namespace WgObfuscator.App.Services;

/// <summary>Small observable bag of UI-facing runtime state, shared as a singleton.</summary>
public sealed class ProxyState
{
    private bool _running;
    private string _status = "Stopped";

    public event Action? Changed;

    public bool Running
    {
        get => _running;
        set { if (_running != value) { _running = value; Changed?.Invoke(); } }
    }

    public string Status
    {
        get => _status;
        set { if (_status != value) { _status = value; Changed?.Invoke(); } }
    }

    public void Set(bool running, string status)
    {
        _running = running;
        _status = status;
        Changed?.Invoke();
    }
}

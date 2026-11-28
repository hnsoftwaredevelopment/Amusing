namespace Amusing.Services;

// Load a coherent dialog before publishing it; an older request must not replace a newer selection.
public sealed class RegistrationDialogOpening
{
    private int version;
    public void Cancel() => Interlocked.Increment(ref version);

    public async Task LoadAsync(Func<Task<RegistrationEdit?>> read, Func<Task<bool>> paymentAccess,
        RegistrationEditAction action, Action<RegistrationEdit?, bool> publish)
    {
        var request = Interlocked.Increment(ref version);
        var registration = await read();
        var editable = action != RegistrationEditAction.Payment || await paymentAccess();
        if (request == Volatile.Read(ref version))
            publish(registration, editable);
    }
}

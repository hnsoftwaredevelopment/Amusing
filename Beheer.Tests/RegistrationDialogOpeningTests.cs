using Amusing.Services;
using Xunit;

namespace Beheer.Tests;

public class RegistrationDialogOpeningTests
{
    [Fact]
    public async Task PendingPermissionCheckNeverPublishesPartialOrOlderRegistration()
    {
        var opening = new RegistrationDialogOpening();
        var first = new RegistrationEdit(1, 10, "A", null, null, null, null, 1, 1, false, false, false) { PaidAmount = 80 };
        var second = first with { GroupId = 20, Name = "B", PaidAmount = 35 };
        var permission = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        RegistrationEdit? visible = null;
        bool? editable = null;
        void Publish(RegistrationEdit? row, bool allowed) { visible = row; editable = allowed; }

        var pending = opening.LoadAsync(() => Task.FromResult<RegistrationEdit?>(first),
            () => permission.Task, RegistrationEditAction.Payment, Publish);
        Assert.Null(visible);
        await opening.LoadAsync(() => Task.FromResult<RegistrationEdit?>(second),
            () => Task.FromResult(false), RegistrationEditAction.Payment, Publish);
        Assert.Equal(second, visible);
        Assert.False(editable);
        permission.SetResult(true);
        await pending;
        Assert.Equal(second, visible);
        Assert.False(editable);
    }

    [Fact]
    public async Task ClosingOrSavingCancelsPendingOpening()
    {
        var opening = new RegistrationDialogOpening();
        var read = new TaskCompletionSource<RegistrationEdit?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = false;
        var pending = opening.LoadAsync(() => read.Task, () => Task.FromResult(true),
            RegistrationEditAction.Details, (_, _) => published = true);
        opening.Cancel();
        read.SetResult(new(1, 10, "A", null, null, null, null, 1, 1, false, false, false));
        await pending;
        Assert.False(published);
    }
}

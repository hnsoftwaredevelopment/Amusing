using Amusing.Facturatie;
using Amusing.Models;
using Amusing.Services;
using Amusing.Helpers;

using Bit.BlazorUI;

using Blazorise;

using DocumentFormat.OpenXml.Spreadsheet;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

using Syncfusion.Blazor.Grids;
using Syncfusion.Blazor.Grids.Internal;
using Syncfusion.Blazor.Inputs;
using Syncfusion.Blazor.Navigations;
using Syncfusion.Blazor.RichTextEditor;

using static Amusing.Components.Pages.OverviewEmailAddresses;

namespace Amusing.Components.Pages;

public partial class MaintenanceGroups : ComponentBase
{
    [Inject] protected CountryService CountryService { get; set; } = default!;
    [Inject] protected GenreService GenreService { get; set; } = default!;
    [Inject] protected GroupService GroupService { get; set; } = default!;
    [Inject] protected LoggingService LoggingService { get; set; } = default!;
    [Inject] protected PersonService PersonService { get; set; } = default!;
    [Inject] protected RegistrationService RegistrationService { get; set; } = default!;
    [Inject] protected ToastService ToastService { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "groupId")]
    public long? RequestedGroupId { get; set; }

    private long? _appliedGroupId;
    private bool _initialLoadDone = false;
    private bool _selectFirstRowActivePending;
    private bool _selectFirstRowUnrelatedPending;
    private readonly HashSet<uint> _loadedGroupDetailIds = [];

    private bool IsDeleteEnabled => SelectedGroup?.GroupId != 0;

    private bool IsLoading = false;

    private bool IsPersonsTabEnabled => SelectedGroup?.GroupId != 0;

    private const long LogoMaxImageSize = 8 * 1024 * 1024; // 8 MB
    private const long PhotoMaxImageSize = 16 * 1024 * 1024; // 16 MB

    private GroupModel? SelectedGroup;
    private GroupModel? SelectedGroupOriginal;
    private int currentTabIndex = 0;
    private int VisibleRowCount = 0;
    private List<CountryModel> Countries = [];
    private List<GenreModel> Genres = [];
    private List<GroupModel> Groups = [];
    private List<PersonModel> ActivePersonsList = new();
    private List<PersonModel> UnrelatedPersonsList = new();
    private List<GroupRegistrationModel> GroupRegistrations = new();
    private PersonFestivalModel? LatestFestival;
    private SfGrid<GroupModel>? GridRef;
    private SfGrid<PersonModel>? ActivePersonGridRef;
    private SfGrid<PersonModel>? UnrelatedPersonGridRef;
    private SfTab? GroupTab;
    private string FileName = "Koren";
    private string? LogoUploadErrorMessage;
    private string? PhotoUploadErrorMessage;
    public List<ContextMenuItemModel>? ActivePersonsContextMenuItems;
    public List<ContextMenuItemModel>? UnrelatedPersonsContextMenuItems;

    public string SelectedGroupName
    {
        get => SelectedGroup?.Name ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.Name = value; }
    }

    public string SelectedGroupCity
    {
        get => SelectedGroup?.City ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.City = value; }
    }

    public string SelectedGroupCountry
    {
        get => SelectedGroup?.Country ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.Country = value; }
    }

    private string? bankAccountError;

    public string SelectedGroupBankAccount
    {
        get => SelectedGroup?.BankAccount ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.BankAccount = value; bankAccountError = null; }
    }

    public string SelectedGroupWebsite
    {
        get => SelectedGroup?.Website ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.Website = value; }
    }

    public string SelectedGroupEmail
    {
        get => SelectedGroup?.Email ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.Email = value; }
    }

    public string SelectedGroupDescription
    {
        get => SelectedGroup?.Description ?? string.Empty;
        set { if (SelectedGroup != null) SelectedGroup.Description = value; }
    }

    public uint SelectedGroupGenreId
    {
        get => SelectedGroup?.GenreId ?? 0;
        set { if (SelectedGroup != null) SelectedGroup.GenreId = value; }
    }

    private bool IsRegisteredForLatestFestival =>
        LatestFestival is not null &&
        GroupRegistrations.Any(registration => registration.FestivalId == LatestFestival.FestivalId);

    private bool CanRegisterForLatestFestival =>
        permissions.Contains(BeheerActionAuthorization.RegistrationCreate) &&
        SelectedGroup is not null &&
        SelectedGroup.GroupId != 0 &&
        LatestFestival is not null &&
        !IsRegisteredForLatestFestival;

    public async Task OnContextMenuClickActivePerson(ContextMenuClickEventArgs<PersonModel> args)
    {
        if (args.Item.Items?.Count > 0)
            return;

        var selected = args.RowInfo.RowData;
        if (args.Item.Id.StartsWith("role-"))
        {
            await PersonService.ModifyPersonRoleAsync(selected.GroupId, selected.PersonId, args.Item.Text);
            string logMessage = $"<_userName> heeft de rol van {AuditLogMessageBuilder.BuildPersonName( selected )} bij het koor {SelectedGroup?.Name} aangepast naar {args.Item.Text}.";
            await LoggingService.WriteUserActionGroupAsync( selected.GroupId, "Beheer", "Groepen", "success", logMessage );
            await ToastService.ShowSuccessAsync( $"De rol van {AuditLogMessageBuilder.BuildPersonName( selected )} bij {SelectedGroup?.Name} is opgeslagen." );
        }
        else if (args.Item.Id.StartsWith("make"))
        {
            await PersonService.DeletePersonRoleAsync(selected.GroupId, selected.PersonId);
            string logMessage = $"<_userName> heeft {AuditLogMessageBuilder.BuildPersonName( selected )} verwijderd als relatie van het koor {SelectedGroup?.Name}.";
            await LoggingService.WriteUserActionGroupAsync( selected.GroupId, "Beheer", "Groepen", "success", logMessage );
            await ToastService.ShowSuccessAsync( $"{AuditLogMessageBuilder.BuildPersonName( selected )} is verwijderd als relatie van {SelectedGroup?.Name}." );
        }

        await SetupPersonTabAsync();
    }

    public async Task OnContextMenuClickUnrelatedPerson(ContextMenuClickEventArgs<PersonModel> args)
    {
        if (args.Item.Items?.Count > 0)
            return;

        var selected = args.RowInfo.RowData;
        await PersonService.InsertNewPersonRoleAsync(SelectedGroup.GroupId, selected.PersonId, args.Item.Text);
        string logMessage = $"<_userName> heeft {AuditLogMessageBuilder.BuildPersonName( selected )} toegevoegd aan het koor {SelectedGroup.Name} met rol {args.Item.Text}.";
        await LoggingService.WriteUserActionGroupAsync( SelectedGroup.GroupId, "Beheer", "Groepen", "success", logMessage );
        await ToastService.ShowSuccessAsync( $"{AuditLogMessageBuilder.BuildPersonName( selected )} is toegevoegd aan {SelectedGroup.Name}." );

        await SetupPersonTabAsync();
    }

    private string? LogoPreview => Amusing.Shared.LegacyChoirImage.Preview(SelectedGroup?.Logo);
    private string? PhotoPreview => Amusing.Shared.LegacyChoirImage.Preview(SelectedGroup?.Photo);

    private async Task OnImageSelected(InputFileChangeEventArgs e, bool isLogo)
    {
        var file = e.File;

        if (isLogo)
        {
            if (file.Size > LogoMaxImageSize)
            {
                LogoUploadErrorMessage = $"Bestand is te groot ({file.Size / 1024 / 1024} MB). " +
                                         $"Maximaal toegestaan: {LogoMaxImageSize / 1024 / 1024} MB.";
                return;
            }
        }
        else
        {
            if (file.Size > PhotoMaxImageSize)
            {
                PhotoUploadErrorMessage = $"Bestand is te groot ({file.Size / 1024 / 1024} MB). " +
                                          $"Maximaal toegestaan: {PhotoMaxImageSize / 1024 / 1024} MB.";
                return;
            }

        }

        LogoUploadErrorMessage = null;
        PhotoUploadErrorMessage = null;

        await using var stream = file.OpenReadStream(PhotoMaxImageSize);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);

        var buffer = ms.ToArray();

        if (isLogo)
        {
            SelectedGroup.Logo = buffer;
        }
        else
        {
            SelectedGroup.Photo = buffer;
        }
    }

    private List<ToolbarItemModel> Tools = new List<ToolbarItemModel>()
    {
        new ToolbarItemModel() { Command = ToolbarCommand.Undo },
        new ToolbarItemModel() { Command = ToolbarCommand.Redo },
        new ToolbarItemModel() { Command = ToolbarCommand.Separator },
        new ToolbarItemModel() { Command = ToolbarCommand.Bold },
        new ToolbarItemModel() { Command = ToolbarCommand.Italic },
        new ToolbarItemModel() { Command = ToolbarCommand.Underline },
        new ToolbarItemModel() { Command = ToolbarCommand.StrikeThrough },
        new ToolbarItemModel() { Command = ToolbarCommand.SuperScript },
        new ToolbarItemModel() { Command = ToolbarCommand.SubScript },
        new ToolbarItemModel() { Command = ToolbarCommand.Separator },
        new ToolbarItemModel() { Command = ToolbarCommand.FontSize },
        new ToolbarItemModel() { Command = ToolbarCommand.FontColor },
        new ToolbarItemModel() { Command = ToolbarCommand.BackgroundColor },
        new ToolbarItemModel() { Command = ToolbarCommand.Separator },
        new ToolbarItemModel() { Command = ToolbarCommand.Outdent },
        new ToolbarItemModel() { Command = ToolbarCommand.Indent }
    };

    private IReadOnlySet<string> permissions = new HashSet<string>();

    protected override async Task OnInitializedAsync()
    {
        permissions = await ActionAuthorization.ReadAsync();
        IsLoading = true;

        Task<List<GroupModel>> groupsTask = GroupService.GetAllGroupsAsync();
        Task<List<GenreModel>> genresTask = GenreService.GetGenresAsync();
        Task<List<CountryModel>> countriesTask = CountryService.GetActiveCountriesAsync();
        Task<PersonFestivalModel?> latestFestivalTask = RegistrationService.GetLatestFestivalForMaintenanceAsync();

        await Task.WhenAll( groupsTask, genresTask, countriesTask, latestFestivalTask );

        Groups = await groupsTask;
        if (RequestedGroupId is long id && Groups.All(group => group.GroupId != id)
            && (await GroupService.GetInactiveGroupsAsync()).Any(group => group.GroupId == id))
        {
            NavManager.NavigateTo($"/Maintenance-DeactivatedGroups?groupId={id}", replace: true);
            return;
        }
        Genres = await genresTask;
        Countries = await countriesTask;
        LatestFestival = await latestFestivalTask;

        SelectedGroup = Groups.FirstOrDefault();
        SelectedGroupOriginal = CloneGroup( SelectedGroup );

        IsLoading = false;
    }

    protected override void OnParametersSet()
    {
        if (!_initialLoadDone || _appliedGroupId != RequestedGroupId)
        {
            _appliedGroupId = RequestedGroupId;
            _initialLoadDone = false;
            SelectedGroup = RequestedGroupId is long groupId
                ? Groups.FirstOrDefault(group => group.GroupId == groupId)
                : Groups.FirstOrDefault();
            SelectedGroupOriginal = CloneGroup(SelectedGroup);
        }
    }

    // Helper to create ContextSubmenu based on roles
    private List<MenuItem> CreateRoleMenuItems()
    {
        // Define all roles
        var roles = new[]
    {
            "contactpersoon1",
            "contactpersoon2",
            "dirigent",
            "muzikant",
            "penningmeester",
            "zanger"
        };

        // Define roles that can only exist once
        var exclusiveRoles = new HashSet<string>
        {
            "contactpersoon1",
            "penningmeester",
            "dirigent"
        };

        // Collect already assigned roles
        var assignedRoles = ActivePersonsList.Select(p => p.Role).ToHashSet();

        // Build the menu items
        return roles
            .Where(r =>
                !exclusiveRoles.Contains(r) || // not exclusive, always allowed
                !assignedRoles.Contains(r))    // exclusive, but not yet assigned
            .Select(r => new MenuItem { Text = r, Id = $"role-{r}" })
            .ToList();
    }

    private async Task OnGridDataBound()
    {
        if (!_initialLoadDone && Groups?.Any() == true)
        {
            _initialLoadDone = true;
            await UpdateVisibleRowCountAsync();
            if (SelectedGroup is not null)
            {
                var rowIndex = await GridRef.GetRowIndexByPrimaryKeyAsync(SelectedGroup.GroupId);
                if (rowIndex >= 0)
                    await GridRef.SelectRowAsync(rowIndex);
            }
        }
    }

    private async Task OnActivePersonsDataBound()
    {
        if (_selectFirstRowActivePending)
        {
            _selectFirstRowActivePending = false;
            await ActivePersonGridRef.SelectRowAsync(0); // safe: data is bound
        }
    }

    private async Task OnUnrelatedPersonsDataBound()
    {
        if (_selectFirstRowUnrelatedPending)
        {
            _selectFirstRowUnrelatedPending = false;
            await UnrelatedPersonGridRef.SelectRowAsync(0); // safe: data is bound
        }
    }

    private async Task OnRowSelected(RowSelectEventArgs<GroupModel> args)
    {
        bankAccountError = null;
        InvoicePreview = null;
        InvoiceMessage = null;
        SelectedGroup = args.Data;
        await EnsureSelectedGroupDetailsLoadedAsync();
        SelectedGroupOriginal = CloneGroup( SelectedGroup );


        if (currentTabIndex == 2)
        {
            await SetupPersonTabAsync();
        }
        else if (currentTabIndex == 3)
        {
            await LoadGroupRegistrationsAsync();
        }

        StateHasChanged();
    }

    private async Task UpdateVisibleRowCountAsync()
    {
        if (GridRef is not null)
        {
            var records = await GridRef.GetCurrentViewRecordsAsync();
            await Task.Delay(150);
            VisibleRowCount = records?.Count ?? 0;
            StateHasChanged();
        }
    }

    public async Task OnInput(InputEventArgs args)
    {
        await GridRef.SearchAsync(args.Value);

        await Task.Delay(50);
        await UpdateVisibleRowCountAsync();
    }

    public async Task OnPersonInput(InputEventArgs args)
    {
        await UnrelatedPersonGridRef.SearchAsync(args.Value);
    }

    private bool ValidateBankAccount()
    {
        bankAccountError = null;
        if (SelectedGroup is null || IbanValidation.TryNormalizeOptional(SelectedGroup.BankAccount, out _) ||
            (SelectedGroup.GroupId != 0 && SelectedGroup.BankAccount == SelectedGroupOriginal?.BankAccount))
            return true;

        bankAccountError = GroupService.InvalidIbanMessage;
        return false;
    }

    private async Task SaveGroup()
    {
        if (SelectedGroup is null)
            return;

        var selected = SelectedGroup;
        var proposedBankAccount = selected.BankAccount;
        if (!ValidateBankAccount())
            return;

        await EnsureSelectedGroupDetailsLoadedAsync();
        if (SelectedGroup is null || SelectedGroup.GroupId != selected.GroupId)
            return;

        SelectedGroup.BankAccount = IbanValidation.TryNormalizeOptional(proposedBankAccount, out var iban)
            ? iban
            : proposedBankAccount;

        if (SelectedGroup.GroupId != 0)
        {
            try
            {
                await GroupService.UpdateGroupAsync(SelectedGroup);
            }
            catch (System.ComponentModel.DataAnnotations.ValidationException)
            {
                bankAccountError = GroupService.InvalidIbanMessage;
                return;
            }
            await GroupService.UpdateGroupDetailsAsync(SelectedGroup);
            await LogGroupChangesAsync();
            SelectedGroupOriginal = CloneGroup( SelectedGroup );
            await ToastService.ShowSuccessAsync( $"De wijzigingen voor {SelectedGroup.Name} zijn opgeslagen." );
        }
        else
        {
            // Save the new group and get the new group Id
            var savedId = await GroupService.AddGroupAsync(SelectedGroup);

            // Save the groepdetails using the GroupId
            var record = await GroupService.AddGroupDetailsAsync(SelectedGroup, savedId);

            // Refresh the list
            Groups = await GroupService.GetAllGroupsAsync();
            await GridRef.Refresh();

            // Search the modified record
            var index = Groups.FindIndex(s => s.GroupId == savedId);
            if (index >= 0)
            {
                SelectedGroup = Groups[index];
                await GridRef.SelectRowAsync(index);
            }

            string groupName = string.IsNullOrWhiteSpace( SelectedGroup?.Name ) ? "zonder naam" : SelectedGroup.Name;
            string logMessage = $"<_userName> heeft het koor {groupName} toegevoegd.";
            await LoggingService.WriteUserActionGroupAsync( savedId, "Beheer", "Groepen", "success", logMessage );
            SelectedGroupOriginal = CloneGroup( SelectedGroup );
            await ToastService.ShowSuccessAsync( $"Koor {groupName} is opgeslagen." );
        }
    }

    private async Task AddNewGroup()
    {
        bankAccountError = null;
        InvoicePreview = null;
        InvoiceMessage = null;
        var newGroup = new GroupModel
        {
            GroupId = 0,
            Name = string.Empty,
            Genre = string.Empty,
            City = string.Empty,
            CountryId = string.Empty,
            Country = string.Empty,
            Website = string.Empty,
            Email = string.Empty,
            Photo = Array.Empty<byte>(),
            Logo = Array.Empty<byte>(),
            Description = string.Empty,
            BankAccount = string.Empty,
            Active = 1,
            IsActive = true
        };

        await GridRef.AddRecordAsync(newGroup, 0);
        await GridRef.SelectRowAsync(0);

        SelectedGroup = newGroup;

        StateHasChanged();
    }

    private async Task DeleteGroup()
    {
        if (SelectedGroup is null)
            return;
        uint deletedGroupId = SelectedGroup.GroupId;
        string deletedGroupName = string.IsNullOrWhiteSpace( SelectedGroup.Name ) ? "zonder naam" : SelectedGroup.Name;
        await GroupService.DeleteGroupAsync(SelectedGroup.GroupId);

        var groupModels = await GroupService.GetAllGroupsAsync();

        Groups = await GroupService.GetAllGroupsAsync();
        SelectedGroup = Groups
            .OrderByDescending(f => f.Name)
            .FirstOrDefault();
        await GridRef.Refresh();

        // Select the first record in the grid
        if (Groups.Any())
        {
            SelectedGroup = Groups[0];
            await GridRef.SelectRowAsync(0);
        }
        else
        {
            SelectedGroup = null;
            SelectedGroupOriginal = null;
        }

        string logMessage = $"<_userName> heeft het koor {deletedGroupName} verwijderd.";
        await LoggingService.WriteUserActionGroupAsync( deletedGroupId, "Beheer", "Groepen", "success", logMessage );
        await ToastService.ShowSuccessAsync( $"Koor {deletedGroupName} is verwijderd." );
    }

    private async Task OnTabSelected(SelectEventArgs args)
    {
        currentTabIndex = args.SelectedIndex;

        if ( currentTabIndex == 1 )
        {
            await EnsureSelectedGroupDetailsLoadedAsync();
        }
        else if (currentTabIndex == 2) // 2 = Personstab'
        {
            await SetupPersonTabAsync();
        }
        else if (currentTabIndex == 3) // 3 = Inschrijvingen
        {
            await LoadGroupRegistrationsAsync();
        }
    }

    private async Task LoadGroupRegistrationsAsync()
    {
        if (SelectedGroup is null || SelectedGroup.GroupId == 0)
        {
            GroupRegistrations = [];
            return;
        }

        GroupRegistrations = await RegistrationService.GetGroupRegistrationsByGroupIdAsync(SelectedGroup.GroupId);
        StateHasChanged();
    }

    private async Task RegisterSelectedGroupForLatestFestivalAsync()
    {
        if (!CanRegisterForLatestFestival || SelectedGroup is null || LatestFestival is null)
            return;

        await RegistrationService.RegisterGroupForCurrentFestivalAsync(SelectedGroup.GroupId, LatestFestival.FestivalId);
        string logMessage = $"<_userName> heeft het koor {SelectedGroup.Name} ingeschreven voor festival editie {LatestFestival.Festival}.";
        await LoggingService.WriteUserActionGroupAsync( SelectedGroup.GroupId, "Beheer", "Groepen", "success", logMessage );
        await LoadGroupRegistrationsAsync();
        await ToastService.ShowSuccessAsync( $"{SelectedGroup.Name} is ingeschreven voor editie {LatestFestival.Festival}." );
    }

    private async Task LoadPersonsAsync()
    {
        if (SelectedGroup is null)
            return;

        ActivePersonsList = await PersonService.GetAllActivePersonsByGroupId(SelectedGroup.GroupId);
        UnrelatedPersonsList = await PersonService.GetAllUnrelatedPersonsByGroupId(SelectedGroup.GroupId);

        StateHasChanged(); // Force UI update
    }

    private async Task SetupPersonTabAsync()
    {
        if (SelectedGroup is null)
            return;

        // 1) Load data
        ActivePersonsList = await PersonService.GetAllActivePersonsByGroupId(SelectedGroup.GroupId);
        UnrelatedPersonsList = await PersonService.GetAllUnrelatedPersonsByGroupId(SelectedGroup.GroupId);

        // 2) Build context menus (uses ActivePersonsList for exclusive roles)
        ActivePersonsContextMenuItems = new()
    {
        new ContextMenuItemModel { Text = "Verwijder als relatie van koor", Id = "make-inactive" },
        new ContextMenuItemModel { Text = "Verander de rol in >", Id = "role-parent", Items = CreateRoleMenuItems() }
    };

        UnrelatedPersonsContextMenuItems = new()
    {
        new ContextMenuItemModel { Text = $"Voeg toe voor {SelectedGroup.Name} in de rol van >", Id = "add-to-group", Items = CreateRoleMenuItems() }
    };

        // 3) Ask grids to select first row AFTER they finish databinding
        _selectFirstRowActivePending = ActivePersonsList.Count > 0;
        _selectFirstRowUnrelatedPending = UnrelatedPersonsList.Count > 0;

        StateHasChanged(); // let the two person grids re-render with new data & menus
    }

    private async Task EnsureSelectedGroupDetailsLoadedAsync()
    {
        if ( SelectedGroup is null || SelectedGroup.GroupId == 0 || _loadedGroupDetailIds.Contains( SelectedGroup.GroupId ) )
            return;

        GroupModel? fullGroup = await GroupService.GetGroupByIdAsync( SelectedGroup.GroupId );
        if ( fullGroup is null )
            return;

        int index = Groups.FindIndex( group => group.GroupId == fullGroup.GroupId );
        if ( index >= 0 )
        {
            Groups [ index ] = fullGroup;
        }

        SelectedGroup = fullGroup;
        _loadedGroupDetailIds.Add( fullGroup.GroupId );
        StateHasChanged();
    }

    private async Task LogGroupChangesAsync()
    {
        if ( SelectedGroupOriginal is null || SelectedGroup is null )
            return;

        var diffOptions = new DiffOptions
        {
            ExcludedProperties = [ "GroupId", "CountryId", "GenreId", "IsActive" ]
        };

        var differences = ObjectDiffHelper.GetDifferences( SelectedGroupOriginal, SelectedGroup, diffOptions );
        string subject = $"het koor {SelectedGroup.Name}";

        if ( SelectedGroupOriginal.GenreId != SelectedGroup.GenreId )
        {
            string oldGenre = GetGenreName( SelectedGroupOriginal.GenreId, SelectedGroupOriginal.Genre );
            string newGenre = GetGenreName( SelectedGroup.GenreId, SelectedGroup.Genre );
            string logMessage = $"<_userName> heeft het genre aangepast van {subject} van '{oldGenre}' naar '{newGenre}'.";
            await LoggingService.WriteUserActionGroupAsync( SelectedGroup.GroupId, "Beheer", "Groepen", "success", logMessage );
        }

        foreach ( var diff in differences )
        {
            string logMessage = AuditLogMessageBuilder.BuildChangeReport( subject, diff );
            await LoggingService.WriteUserActionGroupAsync( SelectedGroup.GroupId, "Beheer", "Groepen", "success", logMessage );
        }
    }

    private static GroupModel? CloneGroup( GroupModel? group )
    {
        if ( group is null )
            return null;

        return new GroupModel
        {
            GroupId = group.GroupId,
            Name = group.Name,
            GenreId = group.GenreId,
            Genre = group.Genre,
            City = group.City,
            CountryId = group.CountryId,
            Country = group.Country,
            Website = group.Website,
            Email = group.Email,
            Photo = group.Photo?.ToArray() ?? [],
            Logo = group.Logo?.ToArray() ?? [],
            Description = group.Description,
            BankAccount = group.BankAccount,
            Active = group.Active,
            IsActive = group.IsActive
        };
    }

    private string GetGenreName( uint genreId, string? fallback )
    {
        return Genres.FirstOrDefault( genre => genre.GenreId == genreId )?.Nl
            ?? fallback
            ?? "onbekend genre";
    }
}

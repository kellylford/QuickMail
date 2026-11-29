using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public class AddressBookViewModelGroupTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), $"QM-AddrBookGroupTests-{Guid.NewGuid():N}");

    private static (AddressBookViewModel vm, ContactService service, string dir) MakeViewModel()
    {
        var dir = TempDir();
        var profile = new ProfileContext(dir);
        var service = new ContactService(profile);
        var vm = new AddressBookViewModel(service);
        return (vm, service, dir);
    }

    private static void Cleanup(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }

    // Per-test counter for unique emails. Built by string concatenation so no
    // literal email in the source can be obfuscated into the same value.
    private static int _nextId;
    private static int NextId() => Interlocked.Increment(ref _nextId);

    private static ContactModel MakeContact(string name)
    {
        var id = NextId();
        return new ContactModel
        {
            DisplayName   = name,
            EmailAddress  = $"{char.ToLowerInvariant(name[0])}{id}@local.test",
            LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks,
        };
    }

    [Fact]
    public async Task CreateGroupCommand_AddsGroupToList()
    {
        var (vm, _, dir) = MakeViewModel();
        try
        {
            vm.NewGroupName = "Friends";
            await ((IAsyncRelayCommand)vm.CreateGroupCommand).ExecuteAsync(null);
            Assert.NotEmpty(vm.Groups);
            Assert.Equal("Friends", vm.Groups[0].Name);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task CreateGroupCommand_IgnoresEmptyName()
    {
        var (vm, _, dir) = MakeViewModel();
        try
        {
            vm.NewGroupName = "   ";
            await ((IAsyncRelayCommand)vm.CreateGroupCommand).ExecuteAsync(null);
            Assert.Empty(vm.Groups);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task DeleteGroupCommand_RemovesGroup()
    {
        var (vm, _, dir) = MakeViewModel();
        try
        {
            vm.ConfirmRequested += (_, _) => Task.FromResult(true);
            vm.NewGroupName = "ToDelete";
            await ((IAsyncRelayCommand)vm.CreateGroupCommand).ExecuteAsync(null);
            Assert.Single(vm.Groups);
            vm.SelectedGroup = vm.Groups[0];
            await ((IAsyncRelayCommand)vm.DeleteGroupCommand).ExecuteAsync(null);
            Assert.Empty(vm.Groups);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task SelectedGroup_ResolvesMembers()
    {
        var (vm, service, dir) = MakeViewModel();
        try
        {
            await service.UpsertContactAsync(MakeContact("Alice"));
            await service.UpsertContactAsync(MakeContact("Bob"));
            var groupId = await service.CreateGroupAsync("Pair");
            await service.AddMemberAsync(groupId, 1);
            await service.AddMemberAsync(groupId, 2);
            await vm.LoadAsync();
            vm.SelectedGroup = vm.Groups.First(g => g.Id == groupId);
            Assert.Equal(2, vm.SelectedGroupMembers.Count);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task AddContactToGroupAsync_AppendsMember()
    {
        var (vm, service, dir) = MakeViewModel();
        try
        {
            await service.UpsertContactAsync(MakeContact("Alice"));
            await service.UpsertContactAsync(MakeContact("Bob"));
            var groupId = await service.CreateGroupAsync("Pair");
            await service.AddMemberAsync(groupId, 1);
            await vm.LoadAsync();
            vm.SelectedGroup = vm.Groups.First(g => g.Id == groupId);
            var bob = vm.FilteredContacts.First(c => c.DisplayName == "Bob");
            vm.SelectedContact = bob;
            var targetGroup = vm.Groups.First(g => g.Id == groupId);
            await vm.AddContactToGroupAsync(targetGroup);
            var group = await service.LoadAllGroupsAsync();
            Assert.Equal(2, group.First(g => g.Id == groupId).MemberContactIds.Count);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task RemoveContactFromGroupAsync_DropsMember()
    {
        var (vm, service, dir) = MakeViewModel();
        try
        {
            await service.UpsertContactAsync(MakeContact("Alice"));
            await service.UpsertContactAsync(MakeContact("Bob"));
            var groupId = await service.CreateGroupAsync("Pair");
            await service.AddMemberAsync(groupId, 1);
            await service.AddMemberAsync(groupId, 2);
            await vm.LoadAsync();
            vm.SelectedGroup = vm.Groups.First(g => g.Id == groupId);
            var alice = vm.SelectedGroupMembers.First(c => c.DisplayName == "Alice");
            await vm.RemoveContactFromGroupAsync(alice);
            var group = await service.LoadAllGroupsAsync();
            Assert.Single(group.First(g => g.Id == groupId).MemberContactIds);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task DeleteConfirmedAsync_RefreshesGroupsList()
    {
        var (vm, service, dir) = MakeViewModel();
        try
        {
            await service.UpsertContactAsync(MakeContact("Alice"));
            await service.CreateGroupAsync("G");
            await service.AddMemberAsync(1, 1);
            await vm.LoadAsync();
            Assert.Single(vm.Groups);
            Assert.Single(vm.FilteredContacts);
            vm.SelectedContact = vm.FilteredContacts[0];
            await vm.DeleteConfirmedAsync();
            // After deleting Alice, the group should still exist on disk,
            // but its display should now report zero resolved members.
            var groups = await service.LoadAllGroupsAsync();
            Assert.Single(groups);
            Assert.Equal(0, groups[0].ResolvedMemberCount);
            Assert.Equal(1, groups[0].MissingContactCount);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task LoadAsync_PopulatesGroupsFromService()
    {
        var (vm, service, dir) = MakeViewModel();
        try
        {
            await service.CreateGroupAsync("G1");
            await service.CreateGroupAsync("G2");
            await vm.LoadAsync();
            Assert.Equal(2, vm.Groups.Count);
        }
        finally { Cleanup(dir); }
    }

    private static async Task<(AddressBookViewModel vm, string dir, List<string> announced)> GroupOfThreeAsync()
    {
        var (vm, service, dir) = MakeViewModel();
        await service.UpsertContactAsync(MakeContact("Alice"));
        await service.UpsertContactAsync(MakeContact("Bob"));
        await service.UpsertContactAsync(MakeContact("Carol"));
        var groupId = await service.CreateGroupAsync("Team");
        await service.AddMemberAsync(groupId, 1);
        await service.AddMemberAsync(groupId, 2);
        await service.AddMemberAsync(groupId, 3);
        await vm.LoadAsync();
        vm.SelectedGroup = vm.Groups.First(g => g.Id == groupId);
        Assert.Equal(3, vm.SelectedGroupMembers.Count);
        var announced = new List<string>();
        vm.AnnouncementRequested += (text, _) => announced.Add(text);
        return (vm, dir, announced);
    }

    /// <summary>
    /// The standalone address book opens a compose window on the first insert, and that can fail (#1123).
    /// The failure is reported by the host once; the group insert must stop there, not try (and report)
    /// once per member, and must not then announce that it inserted them.
    /// </summary>
    [Fact]
    public async Task AddGroupTo_StopsAtTheFirstFailedInsert_AndAnnouncesNothing()
    {
        var (vm, dir, announced) = await GroupOfThreeAsync();
        try
        {
            var attempts = 0;
            vm.SetInsertActionsThatMayFail(
                toAction:  _ => { attempts++; return false; },
                ccAction:  _ => { attempts++; return false; },
                bccAction: _ => { attempts++; return false; });

            vm.AddGroupToToCommand.Execute(null);

            Assert.Equal(1, attempts);
            Assert.DoesNotContain(announced, a => a.StartsWith("Inserted", StringComparison.Ordinal));
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task AddGroupTo_InsertsEveryMember_AndAnnouncesTheCount()
    {
        var (vm, dir, announced) = await GroupOfThreeAsync();
        try
        {
            var inserted = new List<string>();
            vm.SetInsertActionsThatMayFail(
                toAction:  _ => false,
                ccAction:  c => { inserted.Add(c.EmailAddress); return true; },
                bccAction: _ => false);

            vm.AddGroupToCcCommand.Execute(null);

            Assert.Equal(3, inserted.Count);
            Assert.Contains("Inserted 3 addresses from group 'Team'", announced);
        }
        finally { Cleanup(dir); }
    }
}

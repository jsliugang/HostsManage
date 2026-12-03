using HostsManage.Models;
using HostsManage.Services;
using Xunit;

namespace HostsManage.Tests;

public sealed class PortAndNotesTests
{
    [Fact]
    public async Task PortForwardStore_PersistsRules()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "testdata", "port-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var store = new PortForwardStore(paths, logger);
        var rule = new PortForwardRule
        {
            Name = "本地 Web",
            ListenAddress = "0.0.0.0",
            ListenPort = 8080,
            TargetAddress = "127.0.0.1",
            TargetPort = 80,
            Note = "开发服务"
        };

        try
        {
            await store.SaveAsync(new[] { rule });
            var loaded = Assert.Single(await store.LoadAsync());
            Assert.Equal("本地 Web", loaded.Name);
            Assert.Equal(8080, loaded.ListenPort);
            Assert.Equal("0.0.0.0:8080  →  127.0.0.1:80", loaded.ForwardText);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [Fact]
    public void PortForwardService_BuildsNetshCommand()
    {
        var rule = new PortForwardRule
        {
            ListenAddress = "0.0.0.0",
            ListenPort = 8080,
            TargetAddress = "127.0.0.1",
            TargetPort = 80
        };

        var command = PortForwardService.BuildCommand(rule);
        Assert.Equal("netsh", command[0]);
        Assert.Contains("listenport=8080", command);
        Assert.Contains("listenaddress=0.0.0.0", command);
        Assert.Contains("connectport=80", command);
        Assert.Contains("connectaddress=127.0.0.1", command);

        var arguments = PortForwardService.BuildNetshArguments(rule);
        Assert.Equal("interface", arguments[0]);
        Assert.DoesNotContain("netsh", arguments);
    }

    [Fact]
    public async Task NotesStore_PersistsNestedFoldersAndNotes()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "testdata", "notes-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var store = new NotesStore(paths, logger);
        var folder = new NoteFolder { Name = "运维" };
        var child = new NoteFolder { Name = "Nginx", ParentId = folder.Id };
        var note = new NoteEntry
        {
            FolderId = child.Id,
            Title = "续签检查",
            Content = "检查证书到期时间"
        };

        try
        {
            var document = new NotesDocument
            {
                Folders = new List<NoteFolder> { folder, child },
                Notes = new List<NoteEntry> { note }
            };
            await store.SaveAsync(document);
            var loaded = await store.LoadAsync();

            Assert.Equal(2, loaded.Folders.Count);
            Assert.Single(loaded.Notes);
            Assert.Equal(child.Id, loaded.Notes[0].FolderId);
            Assert.Equal("续签检查", loaded.Notes[0].Title);
            Assert.Equal("检查证书到期时间", loaded.Notes[0].Content);

            var contentPath = store.GetContentPath(note.Id);
            Assert.True(File.Exists(contentPath));
            Assert.Equal("检查证书到期时间", File.ReadAllText(contentPath));
            var metadata = File.ReadAllText(store.FilePath);
            Assert.DoesNotContain("检查证书到期时间", metadata);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}

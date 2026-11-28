using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LibGit2Sharp;

namespace MyPhpIde.Infrastructure.Services;

public record GitFileChange(string FilePath, string StatusLabel);

public class GitService
{
    public bool IsRepository(string rootPath) => Repository.IsValid(rootPath);

    public void InitRepository(string rootPath)
    {
        if (!Repository.IsValid(rootPath))
        {
            Repository.Init(rootPath);
        }
    }

    public string GetCurrentBranch(string rootPath)
    {
        if (!IsRepository(rootPath)) return "no-git";
        using var repo = new Repository(rootPath);
        return repo.Head?.FriendlyName ?? "main";
    }

    public string GetRemoteUrl(string rootPath)
    {
        if (!IsRepository(rootPath)) return string.Empty;
        using var repo = new Repository(rootPath);
        return repo.Network.Remotes["origin"]?.Url ?? string.Empty;
    }

    public void SetRemoteUrl(string rootPath, string url)
    {
        if (!IsRepository(rootPath)) return;
        using var repo = new Repository(rootPath);
        var remote = repo.Network.Remotes["origin"];
        if (remote == null)
        {
            repo.Network.Remotes.Add("origin", url);
        }
        else if (remote.Url != url)
        {
            repo.Network.Remotes.Update("origin", r => r.Url = url);
        }
    }

    public List<GitFileChange> GetChanges(string rootPath)
    {
        var list = new List<GitFileChange>();
        if (!IsRepository(rootPath)) return list;

        using var repo = new Repository(rootPath);
        var status = repo.RetrieveStatus(new StatusOptions());

        foreach (var item in status.Where(s => s.State != FileStatus.Ignored))
        {
            string label = item.State switch
            {
                FileStatus.NewInWorkdir or FileStatus.NewInIndex => "Added",
                FileStatus.ModifiedInWorkdir or FileStatus.ModifiedInIndex => "Modified",
                FileStatus.DeletedFromWorkdir or FileStatus.DeletedFromIndex => "Deleted",
                FileStatus.RenamedInWorkdir or FileStatus.RenamedInIndex => "Renamed",
                _ => item.State.ToString()
            };
            list.Add(new GitFileChange(item.FilePath, label));
        }

        return list;
    }

    public void CommitAll(string rootPath, string message, string authorName, string authorEmail)
    {
        if (!IsRepository(rootPath)) throw new InvalidOperationException("Репозиторий не инициализирован.");
        if (string.IsNullOrWhiteSpace(message)) throw new ArgumentException("Введите текст коммита.");

        using var repo = new Repository(rootPath);
        Commands.Stage(repo, "*");

        var signature = new Signature(
            string.IsNullOrWhiteSpace(authorName) ? "V-engine Developer" : authorName,
            string.IsNullOrWhiteSpace(authorEmail) ? "dev@v-engine.local" : authorEmail,
            DateTimeOffset.Now);

        repo.Commit(message, signature, signature);
    }

    public void Push(string rootPath, string githubToken)
    {
        if (!IsRepository(rootPath)) throw new InvalidOperationException("Репозиторий не инициализирован.");

        using var repo = new Repository(rootPath);
        var remote = repo.Network.Remotes["origin"]
            ?? throw new InvalidOperationException("Не задан удалённый репозиторий (origin).");

        var options = new PushOptions();
        if (!string.IsNullOrWhiteSpace(githubToken))
        {
            options.CredentialsProvider = (_, _, _) => new UsernamePasswordCredentials
            {
                Username = githubToken,
                Password = string.Empty
            };
        }

        repo.Network.Push(remote, repo.Head.CanonicalName, options);
    }

    public void Pull(string rootPath, string githubToken, string authorName, string authorEmail)
    {
        if (!IsRepository(rootPath)) throw new InvalidOperationException("Репозиторий не инициализирован.");

        using var repo = new Repository(rootPath);
        var options = new PullOptions();
        if (!string.IsNullOrWhiteSpace(githubToken))
        {
            options.FetchOptions = new FetchOptions
            {
                CredentialsProvider = (_, _, _) => new UsernamePasswordCredentials
                {
                    Username = githubToken,
                    Password = string.Empty
                }
            };
        }

        var signature = new Signature(
            string.IsNullOrWhiteSpace(authorName) ? "V-engine Developer" : authorName,
            string.IsNullOrWhiteSpace(authorEmail) ? "dev@v-engine.local" : authorEmail,
            DateTimeOffset.Now);

        Commands.Pull(repo, signature, options);
    }
}

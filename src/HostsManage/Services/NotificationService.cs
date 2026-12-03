using CommunityToolkit.Mvvm.Messaging;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed record AppNotificationMessage(string Message, NotificationKind Kind);

public interface INotificationService
{
    void Show(string message, NotificationKind kind = NotificationKind.Info);
    void Info(string message);
    void Success(string message);
    void Warning(string message);
    void Error(string message);
}

public sealed class NotificationService : INotificationService
{
    public void Show(string message, NotificationKind kind = NotificationKind.Info)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        WeakReferenceMessenger.Default.Send(new AppNotificationMessage(message, kind));
    }

    public void Info(string message) => Show(message, NotificationKind.Info);
    public void Success(string message) => Show(message, NotificationKind.Success);
    public void Warning(string message) => Show(message, NotificationKind.Warning);
    public void Error(string message) => Show(message, NotificationKind.Error);
}

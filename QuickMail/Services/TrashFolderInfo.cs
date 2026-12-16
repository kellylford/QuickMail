namespace QuickMail.Services;

/// <summary>
/// An account's Trash folder, as <see cref="IMailService.FindTrashFolderAsync"/> finds it.
/// </summary>
/// <param name="FullName">The folder's full name on the server.</param>
/// <param name="IsNested">
/// True when it sits inside another folder, such as "Clients/Trash", rather than at the account's top
/// level. A server that keeps every folder inside INBOX ("INBOX.Trash") counts as top level.
/// </param>
public sealed record TrashFolderInfo(string FullName, bool IsNested);

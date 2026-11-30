namespace QuickMail.Models;

/// <summary>
/// A message's header block as the server holds it (<see cref="Raw"/>, folding intact, without the blank
/// line that ends it), and whether it was cut short at <see cref="Helpers.MessageHeaderBlock.MaxBytes"/>.
/// A cut is always made at the end of a line, so <see cref="Raw"/> never ends partway through a header line.
/// </summary>
public sealed record MessageHeaders(string Raw, bool Truncated = false);

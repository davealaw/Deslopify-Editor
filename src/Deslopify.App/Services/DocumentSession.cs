namespace Deslopify.App.Services;

/// <summary>
/// Which document is open, as a value the rest of the app can hold on to.
///
/// This exists because the same bug has now been found three times in three places: a
/// feature stashes the document text it was pointed at, the buffer is then replaced, and the
/// feature goes on to use the text it stashed. For the AI tab that was staleness; for the AI
/// Sweep it was a privacy failure — the previous manuscript transmitted to a provider after
/// the writer had moved on to a different file. Clearing state at each site fixed the site,
/// not the class.
///
/// The remedy is structural rather than diligent. <see cref="Id"/> changes whenever the
/// buffer is replaced by a DIFFERENT document, and every provider call in
/// <see cref="LlmService"/> requires a <see cref="DocumentToken"/> as its first argument. A
/// caller must therefore say which document it believes it is sending, and a token captured
/// before the switch no longer matches after it. A new LLM feature cannot skip the check by
/// forgetting it: it will not compile without a token, and a stale one throws.
///
/// Editing does NOT change the id. An edited document is the same document, which is what
/// makes stale-analysis warnings a separate concern from this one.
/// </summary>
public sealed class DocumentSession
{
    /// <summary>Bumped on every buffer replacement. Starts at 1 so a default token is stale.</summary>
    public int Id { get; private set; } = 1;

    /// <summary>The text of the buffer as the view last reported it.</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>
    /// Raised when a different document takes over the buffer, so per-document state can be
    /// dropped in one place rather than at each of the growing number of call sites.
    /// </summary>
    public event EventHandler? DocumentReplaced;

    /// <summary>
    /// Declares that a different document now owns the buffer. Every token issued before this
    /// is stale from here on, whatever the new document's text turns out to be.
    /// </summary>
    public void Begin()
    {
        Id++;
        Text = string.Empty;
        DocumentReplaced?.Invoke(this, EventArgs.Empty);
    }

    public void SetText(string text) => Text = text ?? string.Empty;

    /// <summary>Takes a token for the document open right now.</summary>
    public DocumentToken Capture() => new(this, Id);
}

/// <summary>
/// A claim about which document some text came from. Cheap to hold, and worthless once the
/// buffer moves on — which is the entire point.
/// </summary>
public readonly record struct DocumentToken(DocumentSession? Session, int Id)
{
    /// <summary>False once a different document has taken over, and for a default token.</summary>
    public bool IsCurrent => Session is not null && Session.Id == Id;

    /// <summary>
    /// The backstop. Thrown rather than returned because the alternative — quietly sending
    /// text from a document the user has closed — is the failure this type exists to prevent,
    /// and it must not be possible to ignore the return value into it.
    /// </summary>
    public void EnsureCurrent()
    {
        if (!IsCurrent)
            throw new StaleDocumentException();
    }
}

/// <summary>
/// Raised when a send was prepared against one document and reached the provider after
/// another had replaced it. Derives from the LLM exception hierarchy so the existing error
/// paths in the view models report it instead of taking the window down.
/// </summary>
public sealed class StaleDocumentException()
    : Llm.LlmException("The document changed while this was being prepared, so nothing was sent. "
                       + "Run it again on the document that is open now.");

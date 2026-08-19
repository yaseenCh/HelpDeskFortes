using SupportDesk.Domain;

namespace SupportDesk.Application.Tickets;

public enum TicketView
{
    All = 0,
    MyTickets = 1,
    MyTeamTickets = 2,
    Unassigned = 3,
    New = 4,
    Open = 5,
    PendingCustomer = 6,
    PendingInternal = 7,
    Resolved = 8,
    Closed = 9,
    SlaAtRisk = 10,
    SlaBreached = 11,
}

public sealed record TicketListFilter
{
    public TicketView View { get; init; } = TicketView.All;
    public string? Search { get; init; }
    public Guid? TeamId { get; init; }
    public Guid? AssignedToUserId { get; init; }
    public TicketStatus? Status { get; init; }
    public TicketPriority? Priority { get; init; }
    public DateTimeOffset? CreatedFromUtc { get; init; }
    public DateTimeOffset? CreatedToUtc { get; init; }
    public string SortBy { get; init; } = "LastActivity";
    public bool SortDescending { get; init; } = true;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
}

public sealed record TicketListItemDto(
    Guid Id,
    string TicketNumber,
    string Subject,
    TicketStatus Status,
    TicketPriority Priority,
    string RequesterEmail,
    string? RequesterName,
    string? TeamName,
    string? AssignedToName,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    DateTimeOffset? FirstResponseDueAtUtc,
    DateTimeOffset? ResolutionDueAtUtc,
    bool SlaBreached);

public sealed record TicketMessageDto(
    Guid Id,
    MessageDirection Direction,
    string FromEmail,
    string? FromName,
    string? Subject,
    string? SanitizedHtmlBody,
    string? PlainTextBody,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset? ReceivedAtUtc,
    string? SentByConsultantName,
    IReadOnlyList<RecipientDto> Recipients,
    IReadOnlyList<AttachmentDto> Attachments);

public sealed record RecipientDto(RecipientType Type, string Email, string? Name);

public sealed record AttachmentDto(Guid Id, string FileName, string ContentType, long SizeBytes);

public sealed record TimelineEntryDto(
    TimelineEventKind Kind,
    DateTimeOffset TimestampUtc,
    string? Actor,
    string Summary,
    TicketMessageDto? Message);

public sealed record TicketDetailDto(
    Guid Id,
    string TicketNumber,
    string Subject,
    TicketStatus Status,
    TicketPriority Priority,
    string RequesterEmail,
    string? RequesterName,
    Guid? TeamId,
    string? TeamName,
    Guid? AssignedToUserId,
    string? AssignedToName,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    DateTimeOffset? FirstResponseAtUtc,
    DateTimeOffset? ResolvedAtUtc,
    DateTimeOffset? ClosedAtUtc,
    DateTimeOffset? FirstResponseDueAtUtc,
    DateTimeOffset? ResolutionDueAtUtc,
    bool FirstResponseBreached,
    bool ResolutionBreached,
    bool SlaPaused,
    int ReopenCount,
    uint RowVersion,
    IReadOnlyList<ParticipantDto> Participants,
    IReadOnlyList<string> Tags,
    IReadOnlyList<TimelineEntryDto> Timeline);

public sealed record ParticipantDto(string Email, string? Name, ParticipantRole Role);

public sealed record CreateTicketRequest
{
    public required string Subject { get; init; }
    public required string RequesterEmail { get; init; }
    public string? RequesterName { get; init; }
    public string? Body { get; init; }
    public Guid? TeamId { get; init; }
    public TicketPriority Priority { get; init; } = TicketPriority.Normal;
}

public sealed record ReplyRequest
{
    public required Guid TicketId { get; init; }
    public required string HtmlBody { get; init; }
    public IReadOnlyList<string> To { get; init; } = [];
    public IReadOnlyList<string> Cc { get; init; } = [];
    public string? SubjectOverride { get; init; }
    /// <summary>Optional status to set atomically with sending (Send & Resolve etc.).</summary>
    public TicketStatus? NewStatus { get; init; }
    public IReadOnlyList<UploadedFile> Attachments { get; init; } = [];
    public uint ExpectedRowVersion { get; init; }
}

public sealed record UploadedFile(string FileName, string ContentType, byte[] Content);

public sealed record InternalNoteRequest
{
    public required Guid TicketId { get; init; }
    public required string HtmlBody { get; init; }
    public IReadOnlyList<UploadedFile> Attachments { get; init; } = [];
}

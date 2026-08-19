namespace SupportDesk.Domain;

public enum TicketStatus
{
    New = 0,
    Open = 1,
    PendingCustomer = 2,
    PendingInternal = 3,
    Resolved = 4,
    Closed = 5,
}

public enum TicketPriority
{
    Low = 0,
    Normal = 1,
    High = 2,
    Critical = 3,
}

public enum MessageDirection
{
    Incoming = 0,
    Outgoing = 1,
    InternalNote = 2,
}

public enum RecipientType
{
    To = 0,
    Cc = 1,
    Bcc = 2,
}

public enum ParticipantRole
{
    Requester = 0,
    Cc = 1,
    Collaborator = 2,
}

public enum RoutingSourceField
{
    Sender = 0,
    SenderDomain = 1,
    Recipient = 2,
    Subject = 3,
    Body = 4,
    SubjectOrBody = 5,
}

public enum RoutingOperator
{
    Equals = 0,
    Contains = 1,
    ContainsAny = 2,
    StartsWith = 3,
    EndsWith = 4,
}

public enum EmailProcessingStatus
{
    Pending = 0,
    Processed = 1,
    Duplicate = 2,
    IgnoredAutomated = 3,
    Failed = 4,
}

public enum SecureActionType
{
    ResolveTicket = 0,
}

public enum BackgroundJobStatus
{
    Pending = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3,
    Abandoned = 4,
}

public enum AttachmentScanStatus
{
    NotScanned = 0,
    Clean = 1,
    Infected = 2,
    ScanFailed = 3,
}

public enum TimelineEventKind
{
    IncomingEmail = 0,
    OutgoingEmail = 1,
    InternalNote = 2,
    StatusChange = 3,
    AssignmentChange = 4,
    PriorityChange = 5,
    SlaEvent = 6,
    SystemEvent = 7,
}

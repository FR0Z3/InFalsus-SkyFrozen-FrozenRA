namespace FrozenRA;

internal sealed record PlayHistoryNode(DetailedPlay Play, PlayHistoryNode Next);

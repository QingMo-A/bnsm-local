using ProtoBuf;

// Fields 1–5 are the original GsCheckGameEntryOk. Old clients skip the
// version fields, so the feature does not require changing content hashes.
[ProtoContract]
internal sealed class AccountRevisionReply
{
    [ProtoMember(1, IsRequired = true)] public bool PollingDataRequested;
    [ProtoMember(2)] public PKUserPollingData? PollingData;
    [ProtoMember(3)] public PKCheckGameEntryData? EntryData;
    [ProtoMember(4, DataFormat = DataFormat.TwosComplement)] public ulong ServerTime;
    [ProtoMember(5, DataFormat = DataFormat.TwosComplement)] public uint ServerTimeZone;
    [ProtoMember(101)] public ulong AccountRevision;
    [ProtoMember(102)] public ulong InventoryRevision;
}

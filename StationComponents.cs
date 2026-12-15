using Colossal.Serialization.Entities;
using Unity.Entities;

namespace MetroStudio
{
    /// <summary>
    /// Group tag on every entity a station build creates (platforms,
    /// exits, pedestrian-path edges/nodes). Members stay independent
    /// vanilla entities; the tag is how a later edit/removal feature
    /// finds the whole station. Version-first serialisation: fields
    /// are only appended behind a version check.
    /// </summary>
    public struct MetroStationMember : IComponentData, IQueryTypeParameter, ISerializable
    {
        public const int CurrentVersion = 1;
        public int GroupId;
        public byte Role; // 0 platform, 1 exit, 2 pedestrian path, 3 node

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(CurrentVersion);
            writer.Write(GroupId);
            writer.Write(Role);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out GroupId);
            reader.Read(out Role);
            // version >= 2: read appended fields here.
        }
    }

    /// <summary>
    /// Receipt on a headless record entity: the inputs the station was
    /// built from, so editing/recovery can re-derive it. Stored as a
    /// byte blob (UTF-8 JSON written by StationBuilder).
    /// </summary>
    public struct MetroStationReceipt : IComponentData, IQueryTypeParameter, ISerializable
    {
        public const int CurrentVersion = 1;
        public int GroupId;
        public int BuiltMembers;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(CurrentVersion);
            writer.Write(GroupId);
            writer.Write(BuiltMembers);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out int version);
            reader.Read(out GroupId);
            reader.Read(out BuiltMembers);
        }
    }

    [InternalBufferCapacity(0)]
    public struct MetroStationReceiptBlob : IBufferElementData, ISerializable
    {
        public byte Value;
        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter => writer.Write(Value);
        public void Deserialize<TReader>(TReader reader) where TReader : IReader => reader.Read(out Value);
    }
}

// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3 || PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.DataReader.Scn;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    // Queries read the last published Archive, not live restore overrides.
    // A missing projection in an older remake save has unknown history.
    [Preserve]
    internal sealed class NativeArchiveQuerySnapshot
    {
        [JsonProperty(Required = Required.Always)]
        public bool MissingScenesKnownAbsent;

        [JsonProperty(Required = Required.Always)]
        public List<NativeArchiveQueryScene> Scenes = new();

        internal bool IsValid() => Scenes != null && Scenes.All(scene => scene != null && scene.IsValid());

        internal NativeArchiveQuerySnapshot Copy() => new()
        {
            MissingScenesKnownAbsent = MissingScenesKnownAbsent,
            Scenes = Scenes.Select(scene => scene.Copy()).ToList(),
        };
    }

    [Preserve]
    internal sealed class NativeArchiveQueryScene
    {
        [JsonProperty(Required = Required.Always)]
        public string City;

        [JsonProperty(Required = Required.Always)]
        public string Room;

        [JsonProperty(Required = Required.Always)]
        public List<NativeArchiveQueryRecord> Records = new();

        internal bool IsValid() => NativeArchiveQueryNames.IsResourceName(City) &&
            NativeArchiveQueryNames.IsResourceName(Room) && Records != null &&
            Records.All(record => record != null && record.IsValid());

        internal NativeArchiveQueryScene Copy() => new()
        {
            City = City,
            Room = Room,
            Records = Records.Select(record => record.Copy()).ToList(),
        };
    }

    [Preserve]
    internal sealed class NativeArchiveQueryRecord
    {
        [JsonProperty(Required = Required.Always)]
        public byte Id;

        [JsonProperty(Required = Required.Always)]
        public byte Type;

        [JsonProperty(Required = Required.Always)]
        public byte Switch;

        // Required even when zero. Other types do not need this byte for163.
        [JsonProperty(Required = Required.AllowNull)]
        public byte? SubState;

#if PAL3A
        // Explicit old-remake checkpoint provenance, never a native Sub byte.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool LegacyChestCheckpoint;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public byte? LegacyChestState;

        public ScnObjectInfo? ObjectInfo;

        public NativeSceneObjectRecord RuntimeRecord;

        [JsonIgnore]
        internal ScnObjectInfo? CompleteInfo => RuntimeRecord?.Info ?? ObjectInfo;
#endif

        internal bool IsValid()
        {
#if PAL3
            // P126 reads Info.switch; it has no A163 chest-Sub consumer.
            return true;
#elif PAL3A
            if (ObjectInfo.HasValue && !NativeArchiveObjectInfo.IsValid(ObjectInfo.Value, Id, Type, Switch) ||
                RuntimeRecord != null && (ObjectInfo.HasValue || !RuntimeRecord.IsValid() ||
                    !NativeArchiveObjectInfo.IsValid(RuntimeRecord.Info, Id, Type, Switch)))
                return false;

            if (LegacyChestCheckpoint)
                return (Type is 26 or 41) && ObjectInfo.HasValue && !SubState.HasValue && RuntimeRecord == null;

            return !LegacyChestState.HasValue && (Type is not (26 or 41) || SubState.HasValue);
#endif
        }

        internal NativeArchiveQueryRecord Copy() => new()
        {
            Id = Id,
            Type = Type,
            Switch = Switch,
            SubState = SubState,
#if PAL3A
            LegacyChestCheckpoint = LegacyChestCheckpoint,
            LegacyChestState = LegacyChestState,
            ObjectInfo = ObjectInfo.HasValue ? NativeObjectInfo.Copy(ObjectInfo.Value) : null,
            RuntimeRecord = RuntimeRecord?.Copy(),
#endif
        };
    }

    internal enum NativeArchiveQueryStatus
    {
        Unknown,
        Absent,
        Found,
    }

    internal readonly struct NativeArchiveQueryResult
    {
        internal NativeArchiveQueryStatus Status
        {
            get;
        }

        internal NativeArchiveQueryRecord Record
        {
            get;
        }

        internal NativeArchiveQueryResult(NativeArchiveQueryStatus status, NativeArchiveQueryRecord record = null)
        {
            Status = status;
            Record = record;
        }
    }

    internal sealed class NativeArchiveQueryLedger
    {
        private NativeArchiveQuerySnapshot _snapshot = Empty(knownAbsent: true);
        private object _revision = new();

        // An asynchronous save may have opened its primary since the last
        // update. Observe that publication before consuming or replacing history.
        internal Action FinishPendingSave
        {
            get; set;
        }

        internal NativeArchiveQuerySnapshot Capture()
        {
            FinishPendingSave?.Invoke();
            return _snapshot.Copy();
        }

        internal void Reset() => Replace(Empty(knownAbsent: true));

        internal void Restore(NativeArchiveQuerySnapshot snapshot)
        {
            if (snapshot != null && !snapshot.IsValid())
                throw new ArgumentException("Invalid native archive query projection.", nameof(snapshot));

            // Do not infer historical record presence from legacy overrides.
            Replace(snapshot?.Copy() ?? Empty(knownAbsent: false));
        }

        internal void Publish(string city, string room, IEnumerable<NativeArchiveQueryRecord> records) =>
            PreparePublication(city, room, records).Commit();

        internal PreparedPublication PreparePublication(string city, string room, IEnumerable<NativeArchiveQueryRecord> records)
        {
            if (records == null)
                throw new ArgumentNullException(nameof(records));

            FinishPendingSave?.Invoke();
            object revision = _revision;
            // Build and validate before replacing anything. An unsuccessful
            // producer must not publish a partial scene or keep its old tail.
            var scene = new NativeArchiveQueryScene
            {
                City = city,
                Room = room,
                Records = records.Select(record => record?.Copy()).ToList(),
            };
            if (!scene.IsValid())
                throw new ArgumentException("Invalid native archive scene query projection.", nameof(records));

            // Stored scene records are private and never mutated in place.
            // Share unchanged private rows; exposed snapshots are deep copies.
            var ready = new NativeArchiveQuerySnapshot
            {
                MissingScenesKnownAbsent = _snapshot.MissingScenesKnownAbsent,
                Scenes = new List<NativeArchiveQueryScene>(_snapshot.Scenes),
            };
            int index = ready.Scenes.FindIndex(saved => NativeArchiveQueryNames.Matches(saved.City, city) &&
                NativeArchiveQueryNames.Matches(saved.Room, room));
            if (index >= 0)
                ready.Scenes[index] = scene;
            else
                ready.Scenes.Add(scene);
            return new PreparedPublication(this, revision, ready);
        }

        internal NativeArchiveQueryResult Lookup(string city, string room, int objectId)
        {
            FinishPendingSave?.Invoke();
            // Archive.FindObj and163 compare the complete int32 against the
            // zero-extended byte ID. Only live126 uses a low-WORD argument.
            // No possible archived byte ID matches an out-of-range request,
            // even when an older save's scene history is unknown.
            if (objectId is < 0 or > byte.MaxValue)
                return new NativeArchiveQueryResult(NativeArchiveQueryStatus.Absent);

            foreach (NativeArchiveQueryScene scene in _snapshot.Scenes)
            {
                if (!NativeArchiveQueryNames.Matches(scene.City, city) ||
                    !NativeArchiveQueryNames.Matches(scene.Room, room))
                    continue;

                foreach (NativeArchiveQueryRecord record in scene.Records)
                    if (record.Id == objectId)
                        return new NativeArchiveQueryResult(NativeArchiveQueryStatus.Found, record.Copy());

                return new NativeArchiveQueryResult(NativeArchiveQueryStatus.Absent);
            }

            return new NativeArchiveQueryResult(_snapshot.MissingScenesKnownAbsent
                ? NativeArchiveQueryStatus.Absent : NativeArchiveQueryStatus.Unknown);
        }

        private void Replace(NativeArchiveQuerySnapshot snapshot)
        {
            FinishPendingSave?.Invoke();
            _revision = new object();
            _snapshot = snapshot;
        }

        // The native save publishes after opening its output, before writing.
        // Build/copy/validate before entering the slot's synchronous file lock;
        // Commit only installs the prepared private data and revision token.
        internal sealed class PreparedPublication
        {
            private readonly NativeArchiveQueryLedger _owner;
            private readonly object _before;
            private readonly object _after = new();
            private readonly NativeArchiveQuerySnapshot _ready;

            internal PreparedPublication(NativeArchiveQueryLedger owner, object before, NativeArchiveQuerySnapshot ready)
            {
                _owner = owner;
                _before = before;
                _ready = ready;
            }

            internal NativeArchiveQuerySnapshot Capture() => _ready.Copy();

            internal void Commit()
            {
                if (!ReferenceEquals(_owner._revision, _before))
                    throw new InvalidOperationException("Native archive changed after this publication was prepared.");
                _owner._snapshot = _ready;
                _owner._revision = _after;
            }
        }

        private static NativeArchiveQuerySnapshot Empty(bool knownAbsent) => new()
        {
            MissingScenesKnownAbsent = knownAbsent,
        };
    }

    // Native resource names use ASCII bytes. This implements their case fold
    // and NUL terminator, not arbitrary Unicode or CRT-locale equivalence.
    internal static class NativeArchiveQueryNames
    {
        internal static bool IsResourceName(string value) => value is { Length: > 0 and <= 64 } &&
            value.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'z' or
                >= 'A' and <= 'Z' or '_' or '-');

        internal static bool Matches(string left, string right)
        {
            if (left == null || right == null)
                return false;

            int leftLength = CStringLength(left);
            if (leftLength != CStringLength(right))
                return false;

            for (int index = 0; index < leftLength; index++)
                if (Fold(left[index]) != Fold(right[index]))
                    return false;

            return true;
        }

        private static int CStringLength(string value)
        {
            int end = value.IndexOf('\0');
            return end >= 0 ? end : value.Length;
        }

        private static char Fold(char value) => value is >= 'A' and <= 'Z' ? (char)(value + ('a' - 'A')) : value;
    }
}
#endif

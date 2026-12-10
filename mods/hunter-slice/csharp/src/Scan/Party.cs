using System;
using System.Collections.Generic;
using System.Globalization;

namespace HunterSlice;

// the local player, the party and the stage read from memory, scan thread only
static class Party
{
    const int MaxDamageHistorySize = 100;

    public static ulong Address;
    public static string Name = "";
    public static int HighRank;
    public static int StageId = -1;
    public static bool InHuntingZone;
    public static bool InHub;
    public static int Weapon = 255;
    public static readonly Dictionary<ulong, PartyMember> Members = [];
    public static int PartySize;

    public static string RemoteProbe = "";

    public static Action OnStageUpdate;
    public static Action<PartyMember> OnMemberJoin, OnMemberLeave, OnDamageDealt;

    public static void Reset()
    {
        Address = 0;
        Name = "";
        HighRank = 0;
        StageId = -1;
        InHuntingZone = false;
        InHub = false;
        Weapon = 255;
        Members.Clear();
        PartySize = 0;
    }

    public static void ScanBasic()
    {
        ulong local = Mem.Read("Game::PlayerManager", AddressMap.Off("Player::Local"));
        Address = local != 0 ? Mem.Ptr(local) : 0;
        ulong context = Address != 0 ? Mem.ReadPtr(Address, AddressMap.Off("Player::Context")) : 0;
        ulong hunterRank = Mem.Read("Game::SaveManager", AddressMap.Off("Save::Player::HunterRank"));
        ulong namePointer = context != 0 ? Mem.Ptr(context + 0x38) : 0;
        Name = Mem.String(namePointer) ?? "";
        HighRank = hunterRank != 0 ? Mem.I32(hunterRank) ?? 0 : 0;
    }

    public static void ScanStage()
    {
        ulong context = Address != 0 ? Mem.ReadPtr(Address, AddressMap.Off("Player::Stage")) : 0;
        int stageId = context != 0 ? Mem.I32(context + 0x88) ?? 0 : 0;
        bool isSafeZone = context != 0 && (Mem.U8(context + 0xC5) ?? 0) != 0;

        ulong pause = Mem.Read("Game::PauseManager", AddressMap.Off("Game::PauseState"));
        int pauseState = pause != 0 ? Mem.I32(pause) ?? 0 : 0;
        bool isLoading = (pauseState & 6) > 0;
        bool isInSafeAreaForced = stageId is 14 or 12;

        InHuntingZone = !isSafeZone && stageId >= 0 && !isInSafeAreaForced && !isLoading && Name != "";
        InHub = isInSafeAreaForced && !isLoading;

        if (isLoading) SetStage(-1);
        if (stageId != StageId && isLoading) return;
        SetStage(stageId);
    }

    static void SetStage(int value)
    {
        if (value == StageId) return;
        StageId = value;
        OnStageUpdate?.Invoke();
    }

    static int ReadWeapon(ulong playerBase)
    {
        ulong gear = playerBase != 0 ? Mem.ReadPtr(playerBase, AddressMap.Off("Player::Gear")) : 0;
        return gear != 0 ? Mem.U8(gear + 0xC8) ?? 255 : 255;
    }

    public static void ScanWeapon() => Weapon = ReadWeapon(Address);

    static void ReadStatus(ulong playerBase, PartyMember data)
    {
        ulong affinity = Mem.ReadPtr(playerBase, AddressMap.Off("Player::Status::Affinity"));
        ulong damage = Mem.ReadPtr(playerBase, AddressMap.Off("Player::Status::Damage"));
        data.Affinity = affinity != 0 ? Crypto.DecryptFloat(Mem.Ptr(affinity + 0x20)) : null;
        data.RawAttack = damage != 0 ? Crypto.DecryptFloat(Mem.Ptr(damage + 0x18)) : null;
        float? elemental = damage != 0 ? Crypto.DecryptFloat(Mem.Ptr(damage + 0x40)) : null;
        data.ElementalAttack = elemental.HasValue ? Math.Round(elemental.Value * 10.0) : null;
    }

    public static float ReadHistoricalDamage(ulong history)
    {
        if (history == 0) return 0;
        ulong elements = Mem.Ptr(history + 0x10);
        int size = Mem.I32(history + 0x18) ?? 0;
        if (elements == 0 || size <= 0) return 0;

        ulong offset = 0x20;
        int safeSize = size;
        if (safeSize > MaxDamageHistorySize)
        {
            offset += 8UL * (ulong)(safeSize - MaxDamageHistorySize);
            safeSize = MaxDamageHistorySize;
        }

        bool hasQuestTargets = TargetKeys.HasQuestTargets;
        float total = 0;
        for (int i = 0; i < safeSize; i++)
        {
            ulong entry = Mem.Ptr(elements + offset + (ulong)i * 8);
            if (entry == 0) continue;
            float? damage = Mem.F32(entry + 0x10);
            int? key = Mem.I32(entry + 0x18);
            if (damage == null || key == null) continue;
            bool inExpedition = !hasQuestTargets && TargetKeys.IsMonster(key.Value);
            bool inQuest = hasQuestTargets && TargetKeys.IsQuestTarget(key.Value);
            if (inQuest || inExpedition) total += damage.Value;
        }
        return total;
    }

    static float QuestSyncedLocalDamage()
    {
        ulong address = Mem.Read("Game::QuestManager", AddressMap.Off("Quest::LocalPlayer::Damage"));
        return address != 0 ? Mem.F32(address) ?? 0 : 0;
    }

    static float QuestSyncedRemoteDamage(int index, out string status)
    {
        ulong address = Mem.Read("Game::QuestManager", AddressMap.Off("Quest::RemotePlayer::Damage"));
        if (address == 0)
        {
            status = "chain broken";
            return 0;
        }
        float? value = Mem.F32(address + (ulong)index * 0x78);
        status = value == null ? "unreadable" : value > 0 ? "ok" : "zero";
        RemoteProbe = string.Format(CultureInfo.InvariantCulture, "index {0} at 0x{1:X}: {2}", index,
            address + (ulong)index * 0x78, value?.ToString("F1", CultureInfo.InvariantCulture) ?? "unreadable");
        return value ?? 0;
    }

    static float DamageByPlayer(ulong playerBase, int index, out string source, out string syncedStatus)
    {
        float synced;
        if (playerBase == Address)
        {
            synced = QuestSyncedLocalDamage();
            syncedStatus = synced > 0 ? "ok" : "zero";
        }
        else
        {
            synced = QuestSyncedRemoteDamage(index, out syncedStatus);
        }
        if (synced > 0)
        {
            source = "synced";
            return synced;
        }
        source = "history";
        ulong history = Mem.ReadPtr(playerBase, AddressMap.Off("Player::DamageHistory"));
        return ReadHistoricalDamage(history);
    }

    static void RemoveMember(ulong id)
    {
        if (!Members.TryGetValue(id, out var member)) return;
        Members.Remove(id);
        Log.Debug(string.Format("Removed player from party id: {0:X} {1}", id, member.Name));
        OnMemberLeave?.Invoke(member);
    }

    static void ClearParty()
    {
        foreach (ulong id in new List<ulong>(Members.Keys)) RemoveMember(id);
    }

    static void UpdateMember(PartyMember data)
    {
        if (!Members.TryGetValue(data.Id, out var member))
        {
            Members[data.Id] = data;
            Log.Debug(string.Format("Added new player to party id: {0:X} {1} {2}", data.Id, data.Name, data.Weapon));
            OnMemberJoin?.Invoke(data);
            return;
        }
        bool changed = member.Damage != data.Damage;
        member.Name = data.Name;
        member.IsNpc = data.IsNpc;
        member.IsMyself = data.IsMyself;
        member.RawDamage = data.RawDamage;
        member.DamageSource = data.DamageSource;
        member.SyncedStatus = data.SyncedStatus;
        member.HunterRank = data.HunterRank;
        member.Index = data.Index;
        member.QuestIndex = data.QuestIndex;
        member.Weapon = data.Weapon;
        member.Affinity = data.Affinity;
        member.RawAttack = data.RawAttack;
        member.ElementalAttack = data.ElementalAttack;
        member.Damage = data.Damage;
        if (changed) OnDamageDealt?.Invoke(member);
    }

    static void UpdateParty(List<PartyMember> list)
    {
        var keep = new HashSet<ulong>();
        foreach (var data in list) keep.Add(data.Id);
        PartySize = list.Count;
        foreach (ulong id in new List<ulong>(Members.Keys))
        {
            if (!keep.Contains(id)) RemoveMember(id);
        }
    }

    static string NpcName(int id) =>
        Config.NpcNames.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var name) ? name : "Unknown " + id;

    static void AddNpcPartyMembers(int playerCount, List<PartyMember> members)
    {
        ulong slot = Mem.Read("Game::NpcManager", AddressMap.Off("Npcs::Party"));
        ulong array = slot != 0 ? Mem.Ptr(slot) : 0;
        if (array == 0) return;

        int count = Math.Max(0, Math.Min(Mem.ArrayLength(array), 10));
        int index = 0;
        for (int i = 0; i < count; i++)
        {
            ulong npc = Mem.Ptr(array + 0x20 + (ulong)i * 8);
            if (npc == 0) continue;
            int? state = Mem.I32(npc + 0x44);
            int? type = Mem.I32(npc + 0x38);
            if (state != 2 || type == 3) continue; // in the party and not the handler

            ulong context = Mem.Ptr(npc + 0x28);
            ulong creation = Mem.Ptr(npc + 0x10);
            int weapon = creation != 0 ? Mem.U8(creation + 0x24) ?? 255 : 255;
            int id = creation != 0 ? Mem.I32(creation + 0x28) ?? -1 : -1;
            if (context == 0 || id <= -1 || weapon == 255) continue;

            ulong history = Mem.ReadPtr(context, AddressMap.Off("Npc::DamageHistory"));
            float damage = ReadHistoricalDamage(history);
            members.Add(new PartyMember
            {
                Id = context,
                Name = NpcName(id),
                IsNpc = true,
                Damage = (int)Math.Floor(damage),
                RawDamage = damage,
                DamageSource = "history",
                HunterRank = 100,
                IsMyself = false,
                Index = playerCount + index,
                Weapon = weapon,
            });
            index++;
        }
    }

    public static void ScanParty()
    {
        if (StageId < 0) return;

        ulong limitedSlot = Mem.Read("Game::PlayerManager", AddressMap.Off("Player::Party"));
        ulong limited = limitedSlot != 0 ? Mem.Ptr(limitedSlot) : 0;
        ulong indexesSlot = Mem.Read("Game::PlayerManager", AddressMap.Off("Player::Quest::PlayerIndexes"));
        ulong indexes = indexesSlot != 0 ? Mem.Ptr(indexesSlot) : 0;

        ulong elements = limited != 0 ? Mem.Ptr(limited + 0x10) : 0;
        int length = limited != 0 ? Mem.I32(limited + 0x18) ?? 0 : 0;
        int? capacity = elements != 0 ? Mem.I32(elements + 0x1C) : null;
        var partyMembers = new int?[4];
        for (int i = 0; i < 4; i++) partyMembers[i] = elements != 0 ? Mem.I32(elements + 0x20 + (ulong)i * 4) : null;
        int indexesCount = indexes != 0 ? Math.Min(Mem.ArrayLength(indexes), 4) : 0;

        if (capacity != 4 || partyMembers[3] == null || indexesCount != 4)
        {
            ClearParty();
            return;
        }

        int membersCount = Math.Max(1, length);
        if (membersCount > 4) return;

        ulong networkParty = Mem.Read("Game::NetworkManager", AddressMap.Off("Network::Party"));
        ulong playerList = Mem.Read("Game::PlayerManager", AddressMap.Off("Player::List"));

        var list = new List<PartyMember>();
        for (int i = 0; i < membersCount; i++)
        {
            int? playerIndex = partyMembers[i];
            if (playerIndex == null || playerList == 0) continue;
            ulong playerPointer = Mem.Ptr(playerList + (ulong)(long)playerIndex.Value * 8);
            if (playerPointer == 0) continue;
            ulong playerBase = Mem.Ptr(playerPointer + 0x10);
            int? state = Mem.I32(playerPointer + 0x4C);
            if (playerBase == 0 || !(state == 6 || Members.ContainsKey(playerBase))) continue;

            ulong context = Mem.ReadPtr(playerBase, AddressMap.Off("Player::Context"));
            ulong networkInfo = context != 0 ? Mem.Ptr(context + 0x40) : 0;
            int? questIndex = networkInfo != 0 ? Mem.I32(networkInfo + 0x28) : null;
            if (questIndex == null || questIndex < 0 || questIndex >= indexesCount) continue;

            int? realPartyIndex = Mem.I32(indexes + 0x20 + (ulong)questIndex.Value * 0x18 + 0x10);
            string name = Mem.String(Mem.Ptr(context + 0x38)) ?? "";
            if (realPartyIndex == null || name == "") continue;

            float damage = DamageByPlayer(playerBase, realPartyIndex.Value, out string source, out string syncedStatus);
            bool isMyself = playerIndex == 0;
            int hunterRank;
            if (isMyself)
            {
                hunterRank = HighRank;
            }
            else
            {
                ulong rank = networkParty != 0
                    ? Mem.ReadFrom(networkParty + (ulong)(long)realPartyIndex.Value * 8, AddressMap.Off("Network::Party::Member::HunterRank"))
                    : 0;
                hunterRank = rank != 0 ? Mem.I32(rank) ?? 0 : 0;
            }

            var data = new PartyMember
            {
                Id = playerBase,
                Index = realPartyIndex.Value,
                IsMyself = isMyself,
                IsNpc = false,
                Name = name,
                Weapon = isMyself ? Weapon : ReadWeapon(playerBase),
                Damage = (int)Math.Floor(damage),
                RawDamage = damage,
                DamageSource = source,
                SyncedStatus = syncedStatus,
                HunterRank = hunterRank,
                QuestIndex = questIndex.Value,
            };
            ReadStatus(playerBase, data);
            list.Add(data);
        }

        AddNpcPartyMembers(membersCount, list);

        UpdateParty(list);
        foreach (var data in list) UpdateMember(data);
    }
}

sealed class PartyMember
{
    public ulong Id;
    public string Name = "";
    public bool IsNpc;
    public bool IsMyself;
    public int Damage;
    public float RawDamage;
    public string DamageSource = "";
    public string SyncedStatus;
    public int HunterRank;
    public int Index;
    public int QuestIndex = -1;
    public int Weapon = 255;
    public float? Affinity;
    public float? RawAttack;
    public double? ElementalAttack;
}

---@diagnostic disable: undefined-global, undefined-doc-name
local util = require("quick_quest_counter.util")
local names = require("quick_quest_counter.names")

local lobby = {}

local QUEST_SESSION_TYPE = 2
local RESULT_TYPE = "app.net_session_manager.SessionManager.cSearchResultQuest"
local SEARCH_INFO_TYPE = "app.net_quest_session.cSearchQuestSessionInfo"
local MULTIPLAY_ENUM = "app.net_quest_session.cCreateQuestSessionInfo.MULTIPLAY_SETTING"
local MISSION_TYPE_ENUM = "app.MissionTypeList.TYPE"
local CALLBACK_TIMEOUT_SECONDS = 15
local SNAPSHOT_DELAY_FRAMES = 3
local MAX_RESULT_SLOTS = 2048
local MAX_ROWS = 120
local ORDER_FROM = 2 -- QUEST_ORDER_FROM.MAP_INSTANCE_QUEST
local START_TYPE = 0 -- QUEST_START_TYPE.QUEST_COUNTER

local methods = util.lazy_methods({
    mission_type = { "app.MissionManager", "getMissionTypeFromID", { "app.MissionIDList.ID" }, false, MISSION_TYPE_ENUM },
    can_open_start_menu = { "app.cGUISystemModuleSystemInputOpenController", "canOpenStartMenu",
        { "System.Boolean" }, true, "System.Boolean" },
    acceptable = { "app.QuestUtil", "checkAcceptable", { "System.Int32", RESULT_TYPE }, true, "System.Boolean" },
    accept = { "app.GUIManager", "acceptQuestFromSearchResult", { RESULT_TYPE, "app.cGUIQuestOrderParam.QUEST_ORDER_FROM",
        "app.cGUIQuestOrderParam.QUEST_START_TYPE", "System.Int32" }, false, "System.Void" },
})
local fields = {}
local frame = 0

local request = { pending = false, kind = "none", started = 0, success = false, snapshot_frame = nil, discard = false }
lobby.request = request
lobby.last_error = nil

local function request_manager()
    local network = sdk.get_managed_singleton("app.NetworkManager")
    if network == nil then error("NetworkManager unavailable") end
    local manager = network:call("get_RequestManager")
    if manager == nil then error("RequestManager unavailable") end
    return manager
end

function lobby.blocked_reason()
    local mission = sdk.get_managed_singleton("app.MissionManager")
    if mission == nil then return "loading" end
    local ok, active = pcall(methods.is_active_quest.call, methods.is_active_quest, mission)
    if not ok then return "loading" end
    if active == true then return "quest" end
    if methods.can_open_start_menu then
        local menu_ok, can_open = pcall(methods.can_open_start_menu.call, methods.can_open_start_menu, nil, false)
        if menu_ok and can_open == false then return "menu" end
    end
    return nil
end

local function convert_network_error(raw, response)
    if raw == 0 then return 0 end
    local network = sdk.get_managed_singleton("app.NetworkManager")
    local error_manager = network and network:call("get_ErrorManager")
    if error_manager == nil then error("NetworkErrorManager unavailable") end
    local tuple = error_manager:ConvertNetworkErrorMessage(raw, response)
    if tuple == nil then error("network error conversion returned nil") end
    return util.integer(tuple.Item1)
end

local function managed(value)
    if value == nil or util.integer(value) == 0 then return nil end
    local ok, result = pcall(sdk.to_managed_object, value)
    return ok and result or nil
end

local HOOK_KEY = "qqc_search_callback"
local function install_hook()
    local method = util.find_method("app.NetworkRequestManager", "searchSessionCallback",
        { "System.Boolean", "System.Int32", "System.Byte[]" }, false, nil)
    sdk.hook(method, function(args)
        local storage = thread.get_hook_storage()
        storage[HOOK_KEY] = nil
        if not request.pending then return end
        storage[HOOK_KEY] = true
        local ok, err = pcall(function()
            local success = util.boolean(args[3]) == true
            local raw = util.integer(args[4]) or -1
            local converted = convert_network_error(raw, managed(args[5]))
            request.success = success and converted == 0
            if not request.success then
                lobby.last_error = string.format("search failed (success=%s raw=%s converted=%s)",
                    tostring(success), tostring(raw), tostring(converted))
            end
        end)
        if not ok then
            request.success = false
            lobby.last_error = "callback read failed: " .. util.text(err)
        end
    end, function(retval)
        local storage = thread.get_hook_storage()
        if storage[HOOK_KEY] then
            storage[HOOK_KEY] = nil
            request.snapshot_frame = frame + SNAPSHOT_DELAY_FRAMES
        end
        return retval
    end)
end

function lobby.refresh_join_available()
    if lobby.join_available then return true end
    lobby.join_available = methods.int32_type ~= nil and methods.accept ~= nil and methods.acceptable ~= nil
    return lobby.join_available
end

function lobby.init()
    methods.int32_type = sdk.find_type_definition("System.Int32")
    methods.is_active_quest = util.find_method("app.MissionManager", "get_IsActiveQuest",
        {}, false, "System.Boolean")
    fields.quest_name = util.has_field(RESULT_TYPE, "questName")
    fields.accepted_at = util.has_field(RESULT_TYPE, "acceptedAt")
    fields.started_at = util.has_field(RESULT_TYPE, "startedAt")
    fields.reserve_weapon = util.has_field(RESULT_TYPE .. ".HunterInfo", "reserveWeaponType")
    lobby.refresh_join_available()
    install_hook()
end

function lobby.start_search(kind)
    if request.pending then return false, "busy" end
    local ok, err = pcall(function()
        local manager = request_manager()
        if manager:checkOffline(QUEST_SESSION_TYPE, 0) ~= true then error("busy_or_offline") end
        local search_info = sdk.create_instance(SEARCH_INFO_TYPE, true)
        if search_info == nil then error("search info creation failed") end
        request.pending, request.kind, request.started = true, kind, os.time()
        request.success, request.snapshot_frame, request.discard = false, nil, false
        manager:searchSession(QUEST_SESSION_TYPE, search_info, 0)
    end)
    if not ok then
        request.pending, request.kind = false, "none"
        local detail = util.text(err)
        if not detail:find("busy_or_offline", 1, true) then lobby.last_error = "search start failed: " .. detail end
        return false, detail
    end
    return true
end

function lobby.discard_pending()
    if request.pending then request.discard = true end
end

local function result_array()
    local session = util.field(request_manager(), "_QuestSession")
    local result = session and util.field(session, "_SearchResultTblQuest")
    local limited = result and util.field(result, "SearchResult")
    local array = limited and util.field(limited, "_Array")
    if array == nil then error("search result array unavailable") end
    local count = util.integer(array:call("get_Count"))
    if not util.whole(count) or count < 0 or count > MAX_RESULT_SLOTS then error("invalid result count") end
    return array, count
end

local function read_list(container, maximum, reader)
    local result = {}
    local array = container and util.field(container, "_Array")
    if array == nil then return result end
    local count = util.integer(array:call("get_Count"))
    if not util.whole(count) or count < 0 or count > maximum then return result end
    for index = 0, count - 1 do
        local item = array:call("get_Item", index)
        local value = item and reader(item)
        if value ~= nil then result[#result + 1] = value end
    end
    return result
end

local function read_target(item)
    local target = {
        id = util.integer(util.field(item, "Id")),
        role = util.integer(util.field(item, "RoleId")),
        legendary = util.integer(util.field(item, "LegendaryId")),
        grade = util.integer(util.field(item, "Grade")),
    }
    if not util.whole(target.id) or target.id < 0 or not util.whole(target.role)
        or not util.whole(target.legendary) then return nil end
    return target
end

local function read_hunter(item)
    local hunter = {
        hr = util.integer(util.field(item, "hr")),
        weapon = util.integer(util.field(item, "weaponType")),
        is_host = util.boolean(util.field(item, "ishost")) == true,
    }
    local ok, name = pcall(util.field, item, "name")
    hunter.name = ok and util.clean_string(name, 32) or nil
    local id_ok, short_id = pcall(util.field, item, "shortHunterId")
    hunter.short_id = id_ok and util.clean_string(short_id, 32) or nil
    if not util.whole(hunter.hr) or hunter.hr < 0 or hunter.hr > 9999 then return nil end
    if not util.whole(hunter.weapon) or hunter.weapon < 0 or hunter.weapon > 13 then hunter.weapon = nil end
    if fields.reserve_weapon then
        local read_ok, value = pcall(util.field, item, "reserveWeaponType")
        value = read_ok and util.integer(value) or nil
        if util.whole(value) and value >= 0 and value <= 13 then hunter.weapon2 = value end
    end
    return hunter
end

local mission_type_cache = {}
local function mission_type_name(quest_id)
    local cached = mission_type_cache[quest_id]
    if cached ~= nil then return cached or nil end
    local method = methods.mission_type
    local mission = sdk.get_managed_singleton("app.MissionManager")
    if method == nil or mission == nil then return nil end
    local result = nil
    local ok, value = pcall(method.call, method, mission, quest_id)
    if ok then result = util.enum_name(MISSION_TYPE_ENUM, util.integer(value)) end
    mission_type_cache[quest_id] = result or false
    return result
end

local function is_acceptable(quest)
    if not lobby.join_available then return true end
    local reason = ValueType.new(methods.int32_type)
    if reason == nil then return true end
    local ok, acceptable = pcall(methods.acceptable.call, methods.acceptable, nil, reason:address(), quest)
    if not ok or type(acceptable) ~= "boolean" then return true end
    return acceptable
end

local function snapshot_quest(quest, index)
    if util.type_of(quest) ~= RESULT_TYPE then error("unexpected result type") end
    local row = {
        session_id = util.field(quest, "questSessionId"),
        quest_id = util.integer(util.field(quest, "questId")),
        field_id = util.integer(util.field(quest, "fieldId")),
        members = util.integer(util.field(quest, "memberNum")),
        maximum = util.integer(util.field(quest, "maxMemberNum")),
        level = util.integer(util.field(quest, "questLevel")),
        multiplay = util.integer(util.field(quest, "multiplaySetting")),
        locked = util.boolean(util.field(quest, "isLocked")) == true,
        auto_accept = util.boolean(util.field(quest, "isAutoAccept")) == true,
        posted_at = fields.accepted_at and util.integer(util.field(quest, "acceptedAt")) or nil,
        started_at = fields.started_at and util.integer(util.field(quest, "startedAt")) or nil,
        index = index,
    }
    if type(row.session_id) ~= "string" or #row.session_id < 1 or #row.session_id > 128 then
        error("invalid questSessionId")
    end
    if not util.whole(row.members) or not util.whole(row.maximum) or row.maximum < 1
        or row.maximum > 4 or row.members < 0 or row.members > row.maximum then
        error("invalid member count")
    end
    local quest_type = mission_type_name(row.quest_id)
    local is_investigation = quest_type == "KEEPQUEST" or quest_type == "INSTANTQUEST"
    local npc_only = util.enum_name(MULTIPLAY_ENUM, row.multiplay) == "NPC_ONLY"

    row.targets = {}
    local seen_targets = {}
    for _, target in ipairs(read_list(util.field(quest, "targetMonster"), 5, read_target)) do
        local valid_grade = util.whole(target.grade) and target.grade >= 1 and target.grade <= 5
        local empty_slot = target.id == 0 and target.role == 0 and target.legendary == 0
        local key = table.concat({ target.id, target.role, target.legendary }, ":")
        if (valid_grade or not (is_investigation or empty_slot)) and not seen_targets[key] then
            seen_targets[key] = true
            target.grade = valid_grade and target.grade or nil
            row.targets[#row.targets + 1] = target
        end
    end

    row.hunters = {}
    for _, hunter in ipairs(read_list(util.field(quest, "hunterInfo"), 4, read_hunter)) do
        if hunter.is_host or hunter.hr >= 1 then row.hunters[#row.hunters + 1] = hunter end
    end
    table.sort(row.hunters, function(left, right) return left.is_host and not right.is_host end)
    while #row.hunters > math.max(row.members, 1) do table.remove(row.hunters) end
    if row.hunters[1] and row.hunters[1].is_host then row.host = row.hunters[1] end

    local template = fields.quest_name and util.field(quest, "questName") or nil
    row.quest_name = names.quest_title(template) or ("Quest " .. tostring(row.quest_id))
    row.field_name = names.field(row.field_id)
    row.quest_type = quest_type
    row.free_slots = row.maximum - row.members
    row.joinable = row.free_slots > 0 and not npc_only and is_acceptable(quest)
    return row
end

-- All rows of the current result table, newest post first.
local function read_results()
    local array, count = result_array()
    local rows, seen = {}, {}
    for index = 0, count - 1 do
        local quest = array:call("get_Item", index)
        if quest ~= nil then
            if #rows >= MAX_ROWS then break end
            local ok, row = pcall(snapshot_quest, quest, index)
            if ok and not seen[row.session_id] then
                seen[row.session_id] = true
                rows[#rows + 1] = row
            elseif not ok then
                util.log_once("row:" .. util.text(row), "row read failed: " .. util.text(row))
            end
        end
    end
    table.sort(rows, function(left, right)
        local lp, rp = left.posted_at or -1, right.posted_at or -1
        if lp ~= rp then return lp > rp end
        return left.index < right.index
    end)
    return rows
end

local function hand_off(session_id, quest_id)
    local array, count = result_array()
    local match = nil
    for index = 0, count - 1 do
        local quest = array:call("get_Item", index)
        if quest ~= nil and util.type_of(quest) == RESULT_TYPE
            and util.field(quest, "questSessionId") == session_id then
            match = quest
            break
        end
    end
    if match == nil then return false, "quest is no longer listed" end
    if util.integer(util.field(match, "questId")) ~= quest_id then return false, "quest changed" end
    local members = util.integer(util.field(match, "memberNum")) or 4
    local maximum = util.integer(util.field(match, "maxMemberNum")) or 4
    if members >= maximum then return false, "quest is full" end
    local reason = ValueType.new(methods.int32_type)
    if reason == nil then return false, "internal error" end
    if methods.acceptable:call(nil, reason:address(), match) ~= true then
        return false, "the game does not allow joining this quest"
    end
    local blocked = lobby.blocked_reason()
    if blocked == "quest" or blocked == "loading" then return false, "cannot join right now" end
    local gui = sdk.get_managed_singleton("app.GUIManager")
    if gui == nil then return false, "GUI unavailable" end
    methods.accept:call(gui, match, ORDER_FROM, START_TYPE, 0)
    return true
end

function lobby.update(join_target)
    frame = frame + 1
    lobby.refresh_join_available()
    if request.pending and request.snapshot_frame == nil
        and os.time() - request.started > CALLBACK_TIMEOUT_SECONDS then
        local kind = request.kind
        request.pending, request.kind = false, "none"
        lobby.last_error = "search timed out"
        return "failed", kind, "search timed out"
    end
    if request.snapshot_frame == nil or frame < request.snapshot_frame then return nil end

    local kind, success, discard = request.kind, request.success, request.discard
    request.pending, request.kind, request.snapshot_frame, request.discard = false, "none", nil, false
    if discard then return "failed", kind, "discarded" end
    if not success then return "failed", kind, lobby.last_error or "search failed" end

    if kind == "join" then
        if join_target == nil then return "join", false, "nothing to join" end
        local ok, result, message = pcall(hand_off, join_target.session_id, join_target.quest_id)
        if not ok then return "join", false, "join failed: " .. util.text(result) end
        return "join", result, message
    end
    local ok, rows = pcall(read_results)
    if not ok then
        lobby.last_error = "snapshot failed: " .. util.text(rows)
        return "failed", kind, lobby.last_error
    end
    lobby.last_error = nil
    return "monitor", rows
end

return lobby

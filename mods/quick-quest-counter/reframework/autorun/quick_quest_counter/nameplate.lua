---@diagnostic disable: undefined-global, undefined-doc-name
-- Quest member icon on lobby nameplates (full for hosts, half for members).
local util = require("quick_quest_counter.util")

local nameplate = { status = "not started", error = nil }

nameplate.MODE_OFF, nameplate.MODE_DETAIL, nameplate.MODE_ALWAYS = 1, 2, 3
nameplate.MODE_LABELS = { "Off", "Only in detail view (L1)", "Always" }

local PART_TYPE = "app.GUI020016PartsPlayer"
local HOOK_KEY = "qqc_nameplate_part"
local NAME_GAP = 8  -- space between the icon and the name text (weapon icon included)

local methods = util.lazy_methods({
    icon = { "app.cGUIQuestMemberIcon", "setQuestMemberIcon",
        { "via.gui.Panel", "System.Boolean", "app.MissionIDList.ID" }, true, "System.Void" },
})

---@type table
local config = nil
local lobby_session = nil
local members = {}   -- short hunter id -> { host, quest_id }
local applied = {}   -- part address -> icon key while shown
local short_ids = {} -- part address -> { user, id }
local home = {}      -- part address -> original icon position
local panels = {}    -- part address -> icon panel, to undo our changes on script reset

local function call(object, name, ...)
    local ok, value = pcall(object.call, object, name, ...)
    if ok then return value end
    return nil
end

local function field(object, name)
    local ok, value = pcall(object.get_field, object, name)
    if ok then return value end
    return nil
end

function nameplate.set_rows(rows)
    local result = {}
    for _, row in ipairs(rows) do
        for _, hunter in ipairs(row.hunters) do
            local id = hunter.short_id
            if id and (result[id] == nil or (hunter.is_host and not result[id].host)) then
                result[id] = { host = hunter.is_host, quest_id = row.quest_id }
            end
        end
    end
    members = result
end

local function quest_of(part, address)
    local user = call(part, "get_NetUserInfo")
    if user == nil then return nil end
    local cached = short_ids[address]
    if cached == nil or cached.user ~= user:get_address() then
        cached = { user = user:get_address(), id = util.clean_string(call(user, "get_ShortHunterId"), 32) }
        short_ids[address] = cached
    end
    return cached.id and members[cached.id] or nil
end

local function show(panel, visible)
    call(panel, "set_Visible(System.Boolean)", visible)
    call(panel, "set_ForceInvisible(System.Boolean)", not visible)
    if visible then
        call(panel, "set_Play(System.Boolean)", true)
        if call(panel, "get_PlayState") ~= "DEFAULT" then call(panel, "set_PlayState(System.String)", "DEFAULT") end
    end
end

-- Left and right edge of the name text (weapon icon included), in the icon parent's coordinates.
local function name_edges(part, parent)
    local name = field(part, "_TextName")
    if name == nil then return nil end
    local position
    if call(name, "get_Parent") == parent then
        position = call(name, "get_Position")
    else
        position = call(name, "getRelativePosition(via.gui.Control)", parent)
    end
    local display = call(name, "get_DisplaySize")
    if position == nil or display == nil then return nil end
    local alignment = util.enum_name("via.gui.PageAlignment", util.integer(call(name, "get_PageAlignment"))) or ""
    local left = position.x
    if alignment:find("^Center") then left = position.x - display.w / 2
    elseif alignment:find("^Right") then left = position.x - display.w end
    return left, left + display.w
end

local function icon_width(panel)
    local texture = call(panel, "get_Child")
    local size = texture and call(texture, "get_Size")
    if size == nil or size.w <= 0 then size = call(panel, "get_Size") end
    return size and size.w or 0
end

local function set_x(panel, x, y)
    local position = call(panel, "get_Position")
    if position ~= nil and (position.x ~= x or position.y ~= y) then
        position.x, position.y = x, y
        call(panel, "set_Position(via.vec3)", position)
    end
end

-- In front of the name normally, behind it in the detail view.
local function place(part, panel, address, detail)
    local origin = home[address]
    if origin == nil then
        local position = call(panel, "get_Position")
        if position == nil then return end
        origin = { x = position.x, y = position.y }
        home[address] = origin
    end
    local left, right = name_edges(part, call(panel, "get_Parent"))
    if left == nil then return end
    local half = icon_width(panel) / 2
    local x = detail and (right + NAME_GAP + half) or (left - NAME_GAP - half + config.nameplate_icon_offset)
    set_x(panel, x, origin.y)
end

local function apply(part)
    local address = part:get_address()
    local panel = field(part, "_QuestIconPanel")
    if panel == nil then return end

    local entry, detail = nil, false
    local mode = config.nameplate_icon_mode
    if config.enabled and mode ~= nameplate.MODE_OFF
        and util.integer(call(part, "getSessionType")) == lobby_session then
        detail = call(part, "isDetailDisp") == true
        if detail or mode == nameplate.MODE_ALWAYS then entry = quest_of(part, address) end
    end

    if entry == nil then
        -- Only undo our own changes.
        if applied[address] then
            applied[address] = nil
            panels[address] = nil
            show(panel, false)
            local origin = home[address]
            if origin then set_x(panel, origin.x, origin.y) end
        end
        return
    end
    local key = (entry.host and "host:" or "member:") .. tostring(entry.quest_id)
    if applied[address] ~= key then
        if methods.icon == nil then error("setQuestMemberIcon unavailable") end
        methods.icon:call(nil, panel, entry.host, entry.quest_id)
        applied[address] = key
    end
    panels[address] = panel
    show(panel, true)
    place(part, panel, address, detail)
end

-- The nameplates outlive a script reload: put every icon back so the next load starts clean.
local function undo_all()
    for address, panel in pairs(panels) do
        pcall(show, panel, false)
        local origin = home[address]
        if origin then pcall(set_x, panel, origin.x, origin.y) end
    end
    panels, applied = {}, {}
end

function nameplate.init(cfg)
    config = cfg
    lobby_session = util.enum_value("app.net_session_manager.SESSION_TYPE", "LOBBY", 1)
    local definition = sdk.find_type_definition(PART_TYPE)
    local late = definition and definition:get_method("onLateUpdate()")
    local every = definition and definition:get_method("updateInfoEveryFrame()")
    if late == nil then error("onLateUpdate not found on " .. PART_TYPE) end
    for index, method in ipairs({ late, every }) do
        local key = HOOK_KEY .. index
        sdk.hook(method, function(args)
            local storage = thread.get_hook_storage()
            storage[key] = nil
            if nameplate.error then return end
            -- When switched off, keep going until our icons are hidden again.
            local active = config.enabled and config.nameplate_icon_mode ~= nameplate.MODE_OFF
            if not active and next(applied) == nil then return end
            storage[key] = sdk.to_managed_object(args[2])
        end, function(retval)
            local storage = thread.get_hook_storage()
            local part = storage[key]
            if part then
                storage[key] = nil
                local ok, err = pcall(apply, part)
                if not ok then
                    nameplate.error = util.text(err)
                    nameplate.status = "stopped after error"
                    util.info("nameplate: stopped after error: " .. nameplate.error)
                end
            end
            return retval
        end)
    end
    re.on_script_reset(undo_all)
    nameplate.status = "active"
end

return nameplate

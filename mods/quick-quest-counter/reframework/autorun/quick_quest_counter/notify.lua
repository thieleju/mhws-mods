---@diagnostic disable: undefined-global, undefined-doc-name
local util = require("quick_quest_counter.util")

local notify = {}

local TITLED_METHOD = "addSystemTextWithTitleLog(app.ChatDef.LOG_ID, ace.cGUIMessageInfo, ace.cGUIMessageInfo, System.Int32, System.Int32, System.Boolean)"
local PLAIN_METHOD = "addSystemLog(System.String)"
local CHAT_LOG_ID = 132
local CHAT_ICON_ID = 34
local SEP = "   "

local WEAPON_SHORT = {
    [0] = "GS", [1] = "SnS", [2] = "DB", [3] = "LS", [4] = "Hammer", [5] = "HH", [6] = "Lance",
    [7] = "GL", [8] = "SA", [9] = "CB", [10] = "IG", [11] = "Bow", [12] = "HBG", [13] = "LBG",
}

function notify.stars(row)
    if util.whole(row.level) and row.level > 0 then return "★" .. tostring(row.level) end
    return nil
end

function notify.progress_label(row)
    if not util.whole(row.started_at) or row.started_at <= 0 then return nil end
    local elapsed = os.time() - row.started_at
    if elapsed < 0 or elapsed > 6 * 3600 then return "In progress" end
    return string.format("In progress %d:%02d", math.floor(elapsed / 60), elapsed % 60)
end

-- "★8 Quest name", shortened to max_chars when given.
function notify.quest_title(row, max_chars)
    local name = row.quest_name or "Lobby Quest"
    if max_chars then name = util.clean_string(name, max_chars) or name end
    local star = notify.stars(row)
    return star and (star .. " " .. name) or name
end

-- "Field   In progress 3:12   Password   Approval"
function notify.detail_line(row)
    local parts = {}
    if row.field_name then parts[#parts + 1] = row.field_name end
    parts[#parts + 1] = notify.progress_label(row)
    if row.locked then parts[#parts + 1] = "Password" end
    if not row.auto_accept then parts[#parts + 1] = "Approval" end
    return table.concat(parts, SEP)
end

local function hunter_text(hunter)
    local text = (hunter.name and (hunter.name .. " ") or "") .. "HR" .. tostring(hunter.hr)
    local weapon = hunter.weapon and WEAPON_SHORT[hunter.weapon]
    return weapon and (text .. " " .. weapon) or text
end

function notify.hunter_line(hunter)
    return (hunter.is_host and "Host: " or "") .. hunter_text(hunter)
end

local function message_info(text)
    local info = sdk.create_instance("ace.cGUIMessageInfo"):add_ref()
    info:call("setMessageInfo(System.String)", text)
    return info
end

local function show(title_text, body)
    local manager = sdk.get_managed_singleton("app.ChatManager")
    if manager == nil then return false end
    local ok = pcall(function()
        manager:call(TITLED_METHOD, CHAT_LOG_ID, message_info(title_text), message_info(body), CHAT_ICON_ID, 0, false)
    end)
    if ok then return true end
    util.log_once("titled_failed", "titled chat notification failed, using a plain chat line")
    return pcall(manager.call, manager, PLAIN_METHOD, title_text .. " - " .. body)
end

function notify.status(message)
    return show("Quick Quest Counter", message)
end

return notify

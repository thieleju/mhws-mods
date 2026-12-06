---@diagnostic disable: undefined-global, undefined-doc-name
local util = require("quick_quest_counter.util")

local names = {}

local ENGLISH = 1
local CURRENT = false
local methods = util.lazy_methods({
    field_name = { "app.GUIUtilApp.MapUtil", "getStageFullName", { "app.FieldDef.STAGE", "System.Guid" }, true, "System.Boolean" },
    tag_replace = { "app.cGUIMessageTagReplacer", "messageTagReplace", { "System.String", "System.String" }, true, "System.String" },
    text_language = { "app.OptionUtil", "getTextLanguage", {}, true, nil },
})
local caches = { field = {}, title = {} }
local language = nil

function names.init()
    methods.guid_type = sdk.find_type_definition("System.Guid")
    methods.message_current = util.find_method("via.gui.message", "get",
        { "System.Guid" }, true, "System.String")
    methods.message_get = util.find_method("via.gui.message", "get",
        { "System.Guid", "via.Language" }, true, "System.String")
    methods.guid_by_name = util.find_method("via.gui.message", "getGuidByName",
        { "System.String" }, true, "System.Guid")
    names.refresh_language()
end

function names.refresh_language()
    local ok, value = pcall(function() return util.integer(methods.text_language:call(nil)) end)
    value = ok and value or nil
    if value ~= language then
        language = value
        caches = { field = {}, title = {} }
    end
end

local function raw_message(guid, lang)
    local value
    if lang == CURRENT then
        value = methods.message_current:call(nil, guid)
    else
        value = methods.message_get:call(nil, guid, lang)
    end
    if type(value) ~= "string" or #value > 2048 or value:find("#Rejected#", 1, true) then return "" end
    return value
end

-- Expands <REF name> placeholders recursively.
local function resolve(guid, lang, depth, budget)
    if depth > 6 or budget.count > 24 then return "" end
    local value = raw_message(guid, lang)
    local parts = {}
    for reference in value:gmatch("<REF ([^>]+)>") do
        budget.count = budget.count + 1
        if budget.count > 24 or #reference > 256 then break end
        local part = resolve(methods.guid_by_name:call(nil, reference), lang, depth + 1, budget)
        if part ~= "" then parts[#parts + 1] = part end
    end
    value = value:gsub("<REF [^>]+>", "")
    if value ~= "" then parts[#parts + 1] = value end
    return table.concat(parts, " ")
end

local function strip_markup(value)
    if type(value) ~= "string" then return nil end
    value = value:gsub("<%s*[Bb][Rr]%s*/?%s*>", " ")
    value = value:gsub("<%s*/?%s*[%a_][%w_%.%-]*[^>]*>", "")
    return util.clean_string(value)
end

function names.message(guid)
    if guid == nil then return nil end
    local ok, value = pcall(function()
        local result = resolve(guid, CURRENT, 0, { count = 0 })
        if result == "" then result = resolve(guid, ENGLISH, 0, { count = 0 }) end
        return result
    end)
    return ok and strip_markup(value) or nil
end

function names.field(field_id)
    local cached = caches.field[field_id]
    if cached ~= nil then return cached or nil end
    local result = nil
    local method = methods.field_name
    if method == nil or ValueType == nil then return nil end
    pcall(function()
        local guid = ValueType.new(methods.guid_type)
        if guid ~= nil and method:call(nil, field_id, guid:address()) == true then
            result = names.message(guid)
        end
    end)
    caches.field[field_id] = result or false
    return result
end

local function escape_pattern(value)
    return (value:gsub("([^%w])", "%%%1"))
end

function names.quest_title(template)
    template = util.clean_string(template, 400)
    if template == nil then return nil end
    local cached = caches.title[template]
    if cached ~= nil then return cached or nil end
    local result = template
    local ok = pcall(function()
        for reference in template:gmatch("<REF ([^>]+)>") do
            local guid = methods.guid_by_name:call(nil, reference)
            local replacement = guid and names.message(guid) or ""
            result = result:gsub(escape_pattern("<REF " .. reference .. ">"), function() return replacement end, 1)
        end
        if methods.tag_replace then
            for tag_name, argument in template:gmatch("<(EMID[%u]*) ([^>]+)>") do
                local replacement = util.clean_string(methods.tag_replace:call(nil, tag_name, argument)) or ""
                result = result:gsub(escape_pattern("<" .. tag_name .. " " .. argument .. ">"),
                    function() return replacement end, 1)
            end
        end
    end)
    result = ok and strip_markup(result) or nil
    caches.title[template] = result or false
    return result
end

return names

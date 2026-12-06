---@diagnostic disable: undefined-global, undefined-doc-name
local util = {}

local TAG = "[QuickQuestCounter] "

function util.info(message)
    log.info(TAG .. tostring(message))
end

local logged_once = {}
function util.log_once(key, message)
    if logged_once[key] then return end
    logged_once[key] = true
    util.info(message)
end

function util.text(value)
    if value == nil then return "nil" end
    local ok, result = pcall(tostring, value)
    return ok and result or "<unprintable>"
end

function util.whole(value)
    return type(value) == "number" and value == value and value > -math.huge
        and value < math.huge and value % 1 == 0
end

function util.integer(value)
    if type(value) == "number" then return value end
    if value == nil then return nil end
    local ok, result = pcall(sdk.to_int64, value)
    return ok and tonumber(result) or nil
end

function util.boolean(value)
    if type(value) == "boolean" then return value end
    local number = util.integer(value)
    if number == nil then return nil end
    return number ~= 0
end

function util.field(object, name)
    if object == nil then error("missing object for field " .. name) end
    return object:get_field(name)
end

function util.type_of(object)
    if object == nil then return "nil" end
    local definition = object:get_type_definition()
    return definition and definition:get_full_name() or "nil"
end

function util.clean_string(value, max_chars)
    if type(value) ~= "string" or #value < 1 or #value > 2048 then return nil end
    local result = value:gsub("[%z\1-\31\127]", " "):gsub("%s+", " "):gsub("^%s*(.-)%s*$", "%1")
    local length = utf8.len(result)
    if not length or length < 1 then return nil end
    max_chars = max_chars or 180
    if length > max_chars then
        local offset = utf8.offset(result, max_chars + 1)
        if offset then result = result:sub(1, offset - 1):gsub("%s+$", "") .. "…" end
    end
    return result
end

local function type_name(definition)
    return definition and definition:get_full_name() or "nil"
end

function util.find_method(owner, name, params, is_static, returns)
    local definition = sdk.find_type_definition(owner)
    if definition == nil then error("type missing: " .. owner) end
    local found = nil
    for _, method in ipairs(definition:get_methods()) do
        if method:get_name() == name and method:is_static() == is_static then
            local parameters = method:get_param_types()
            if #parameters == #params then
                local matches = true
                for index, parameter in ipairs(parameters) do
                    if type_name(parameter) ~= params[index] then matches = false break end
                end
                if matches and (returns == nil or type_name(method:get_return_type()) == returns) then
                    if found ~= nil then error("ambiguous method: " .. owner .. "." .. name) end
                    found = method
                end
            end
        end
    end
    if found == nil then error("method missing: " .. owner .. "." .. name) end
    return found
end

local function optional_method(owner, name, params, is_static, returns)
    local ok, method = pcall(util.find_method, owner, name, params, is_static, returns)
    if ok then return method end
    util.log_once("method:" .. owner .. "." .. name, "optional method unavailable: " .. util.text(method))
    return nil
end

local LAZY_RETRY_SECONDS = 5
function util.lazy_methods(specs)
    local next_try = {}
    return setmetatable({}, { __index = function(methods, key)
        local spec = specs[key]
        if spec == nil then return nil end
        local now = os.clock()
        if (next_try[key] or 0) > now then return nil end
        next_try[key] = now + LAZY_RETRY_SECONDS
        local found = optional_method(spec[1], spec[2], spec[3], spec[4], spec[5])
        if found then rawset(methods, key, found) end
        return found
    end })
end

function util.has_field(owner, name)
    local definition = sdk.find_type_definition(owner)
    if definition == nil then return false end
    for _, member in ipairs(definition:get_fields()) do
        if not member:is_static() and member:get_name() == name then return true end
    end
    return false
end

local enum_cache = {}
function util.enum_name(owner, value)
    local key = owner .. ":" .. tostring(value)
    local cached = enum_cache[key]
    if cached ~= nil then return cached or nil end
    local definition = sdk.find_type_definition(owner)
    local result = false
    if definition ~= nil then
        for _, member in ipairs(definition:get_fields()) do
            if member:is_static() and util.integer(member:get_data(nil)) == value then
                result = member:get_name()
                break
            end
        end
    end
    enum_cache[key] = result
    return result or nil
end

function util.enum_value(owner, name, fallback)
    local ok, value = pcall(function()
        return sdk.find_type_definition(owner):get_field(name):get_data(nil)
    end)
    value = ok and util.integer(value) or nil
    if value == nil then return fallback end
    return value
end

function util.merge_config(defaults, loaded)
    local result = {}
    for key, default in pairs(defaults) do
        local value = nil
        if type(loaded) == "table" then value = loaded[key] end
        if type(value) == type(default) then result[key] = value else result[key] = default end
    end
    return result
end

return util

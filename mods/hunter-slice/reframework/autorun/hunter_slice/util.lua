---@diagnostic disable: undefined-global
local util = {}

local TAG = "[HunterSlice] "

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

function util.merge_config(defaults, loaded)
    local result = {}
    for key, value in pairs(defaults) do
        if type(loaded) == "table" and loaded[key] ~= nil and type(loaded[key]) == type(value) then
            result[key] = loaded[key]
        else
            result[key] = value
        end
    end
    return result
end

function util.now()
    return os.clock()
end

return util

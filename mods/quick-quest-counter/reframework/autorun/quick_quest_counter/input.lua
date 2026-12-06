---@diagnostic disable: undefined-global, undefined-doc-name
local util = require("quick_quest_counter.util")

local input = {}

local PAD_BUTTONS = {
    { "L_UP", "D-Pad Up" }, { "L_DOWN", "D-Pad Down" }, { "L_LEFT", "D-Pad Left" }, { "L_RIGHT", "D-Pad Right" },
    { "R_UP", "Triangle/Y" }, { "R_DOWN", "Cross/A" }, { "R_LEFT", "Square/X" }, { "R_RIGHT", "Circle/B" },
    { "L1", "L1/LB" }, { "L2", "L2/LT" }, { "L3", "L3" }, { "R1", "R1/RB" }, { "R2", "R2/RT" }, { "R3", "R3" },
    { "C_LEFT", "Share/View" }, { "C_RIGHT", "Options/Menu" }, { "C_CENTER", "Touchpad" },
}
local PAD_MASK = 0
for _, button in ipairs(PAD_BUTTONS) do
    button.bit = util.enum_value("ace.ACE_PAD_KEY.BITS", button[1], 0)
    PAD_MASK = PAD_MASK | button.bit
end

function input.pad_bit(name)
    for _, button in ipairs(PAD_BUTTONS) do
        if button[1] == name then return button.bit end
    end
    return 0
end

local KEY_NAMES = {
    [0x04] = "Middle Mouse", [0x05] = "Mouse 4", [0x06] = "Mouse 5",
    [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt",
    [0x13] = "Pause", [0x14] = "Caps Lock", [0x20] = "Space", [0x21] = "Page Up", [0x22] = "Page Down",
    [0x23] = "End", [0x24] = "Home", [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
    [0x2D] = "Insert", [0x2E] = "Delete", [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-",
    [0xBE] = ".", [0xBF] = "/", [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
}
for code = 0x30, 0x39 do KEY_NAMES[code] = string.char(code) end
for code = 0x41, 0x5A do KEY_NAMES[code] = string.char(code) end
for code = 0x60, 0x69 do KEY_NAMES[code] = "Num " .. (code - 0x60) end
for code = 0x70, 0x87 do KEY_NAMES[code] = "F" .. (code - 0x6F) end
local KEY_CODES = {}
for code in pairs(KEY_NAMES) do KEY_CODES[#KEY_CODES + 1] = code end
table.sort(KEY_CODES)

function input.sanitize_keys(list)
    local result = {}
    for _, code in ipairs(type(list) == "table" and list or {}) do
        code = math.tointeger(code)
        if code and KEY_NAMES[code] then result[#result + 1] = code end
    end
    return result
end

local function read_pad()
    local ok, keys = pcall(function()
        local manager = sdk.get_managed_singleton("ace.PadManager")
        local pad = manager and manager:call("get_MainPad()")
        return pad and pad:call("get_KeyOn()")
    end)
    return ok and type(keys) == "number" and (math.tointeger(keys) or 0) & PAD_MASK or 0
end

local function key_down(code)
    local ok, down = pcall(reframework.is_key_down, reframework, code)
    return ok and down == true
end

local pad_now, pad_previous = 0, 0
function input.update()
    pad_previous = pad_now
    pad_now = read_pad()
end

-- Buttons that went down this frame.
function input.pad_pressed()
    return pad_now & ~pad_previous
end

function input.pad_name(bits)
    local list = {}
    for _, button in ipairs(PAD_BUTTONS) do
        if button.bit ~= 0 and bits & button.bit == button.bit then list[#list + 1] = button[2] end
    end
    return #list > 0 and table.concat(list, " + ") or "None"
end

function input.key_name(codes)
    local list = {}
    for _, code in ipairs(codes) do list[#list + 1] = KEY_NAMES[code] or tostring(code) end
    return #list > 0 and table.concat(list, " + ") or "None"
end

local function keys_held(keys)
    if #keys == 0 then return false end
    local ok, drawing = pcall(reframework.is_drawing_ui, reframework)
    if ok and drawing then return false end
    for _, code in ipairs(keys) do
        if not key_down(code) then return false end
    end
    return true
end

local function combo_held(config)
    local pad = config.pad_combo
    if pad ~= 0 and pad_now & pad == pad then return true end
    return keys_held(config.key_combo)
end

-- True on the frame a pad combo becomes fully held.
function input.pad_combo_pressed(bits)
    return bits ~= 0 and pad_now & bits == bits and pad_previous & bits ~= bits
end

-- True on the frame a key combo becomes fully held.
local key_latch = {}
function input.keys_pressed(id, keys)
    local held = keys_held(keys)
    local was = key_latch[id]
    key_latch[id] = held
    return held and not was
end

input.progress = 0
local hold = { started = nil, fired = false }

function input.reset_hold()
    hold.started, hold.fired, input.progress = nil, false, 0
end

function input.poll_hold(config, now)
    if not combo_held(config) then
        input.reset_hold()
        return false
    end
    if hold.fired then return false end
    hold.started = hold.started or now
    local duration = math.max(0.05, config.join_hold_seconds)
    input.progress = math.min(1, (now - hold.started) / duration)
    if now - hold.started >= duration then
        hold.fired, input.progress = true, 0
        return true
    end
    return false
end

local binding = nil
function input.begin_binding(device, slot)
    binding = { device = device, slot = slot, bits = 0, codes = {}, seen = {} }
end
function input.binding_device() return binding and binding.device or nil end
function input.binding_slot() return binding and binding.slot or nil end
function input.cancel_binding() binding = nil end

-- Returns (device, value, slot) when a capture completes.
function input.poll_binding()
    if binding == nil then return nil end
    if binding.device == "pad" then
        if pad_now ~= 0 then
            binding.bits = binding.bits | pad_now
        elseif binding.bits ~= 0 then
            local bits, slot = binding.bits, binding.slot
            binding = nil
            return "pad", bits, slot
        end
        return nil
    end
    local any = false
    for _, code in ipairs(KEY_CODES) do
        if key_down(code) then
            any = true
            if not binding.seen[code] then
                binding.seen[code] = true
                binding.codes[#binding.codes + 1] = code
            end
        end
    end
    if not any and #binding.codes > 0 then
        local codes, slot = binding.codes, binding.slot
        binding = nil
        return "keys", codes, slot
    end
    return nil
end

return input

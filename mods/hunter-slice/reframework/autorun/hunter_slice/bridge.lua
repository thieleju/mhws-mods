---@diagnostic disable: undefined-global
local bridge = {}

local STATE_PATH = "hunter_slice/live/state.json"
local PLOT_PATH = "hunter_slice/live/plot.json"
local DEBUG_PATH = "hunter_slice/live/debug.json"
local STALE_MS = 5000
local DEBUG_INTERVAL = 1

bridge.state = nil
bridge.view = { players = {}, time_elapsed = 0, deaths = 0, max_deaths = 0, max_plot_value = 5 }
bridge.running = false
bridge.age_ms = nil
bridge.debug_lines = {}

local players = {}
local plots = {}
local plot_version = nil
local state_text = nil
local debug_read_at = -math.huge

-- read the text first: json.load_file logs an error while the backend renames the file
local function read_text(path)
    local file = io.open(path, "r")
    if file == nil then return nil end
    local text = file:read("a")
    file:close()
    if text == "" then return nil end
    return text
end

local function load_json(path)
    local text = read_text(path)
    if text == nil then return nil end
    local ok, data = pcall(json.load_string, text)
    return ok and data or nil
end

local function load_plots()
    local data = load_json(PLOT_PATH)
    if type(data) ~= "table" or type(data.plots) ~= "table" then return end
    plots = data.plots
    plot_version = data.version
end

local function build_view(source)
    local view = {
        players = {},
        time_elapsed = source.time_elapsed or 0,
        deaths = source.deaths or 0,
        max_deaths = source.max_deaths or 0,
        max_plot_value = source.max_plot_value or 5,
    }
    local seen = {}
    for _, data in ipairs(source.players or {}) do
        local id = data.id
        local ctx = players[id] or { id = id }
        players[id] = ctx
        seen[id] = true
        ctx.name = data.name
        ctx.damage = data.damage or 0
        ctx.dps = data.dps or 0
        ctx.percentage = data.percentage or 0
        ctx.is_increasing = data.is_increasing
        ctx.weapon = data.weapon
        ctx.hunter_rank = data.hunter_rank
        ctx.is_user = data.is_user
        ctx.is_npc = data.is_npc
        ctx.color_slot = data.color_slot
        ctx.affinity = data.affinity
        ctx.raw_attack = data.raw_attack
        ctx.elemental_attack = data.elemental_attack
        ctx.plot = plots[id] or {}
        view.players[#view.players + 1] = ctx
    end
    for id in pairs(players) do
        if not seen[id] then players[id] = nil end
    end
    return view
end

-- the backend only rewrites state.json on changes (and once a second), so most polls skip the parse
function bridge.poll()
    local text = read_text(STATE_PATH)
    if text ~= nil and text ~= state_text then
        local ok, data = pcall(json.load_string, text)
        if ok and type(data) == "table" and type(data.view) == "table" then
            state_text = text
            bridge.state = data
            if data.view.plot_version ~= plot_version then load_plots() end
            bridge.view = build_view(data.view)
        end
    end
    if bridge.state == nil then
        bridge.running = false
        return
    end
    bridge.age_ms = math.max(0, os.time() * 1000 - (bridge.state.written or 0))
    bridge.running = bridge.age_ms < STALE_MS
end

function bridge.load_debug()
    local now = os.clock()
    if now - debug_read_at < DEBUG_INTERVAL then return bridge.debug_lines end
    debug_read_at = now
    local lines = load_json(DEBUG_PATH)
    if type(lines) == "table" then bridge.debug_lines = lines end
    return bridge.debug_lines
end

return bridge

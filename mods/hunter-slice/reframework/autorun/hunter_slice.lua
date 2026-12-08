---@diagnostic disable: undefined-global
local util = require("hunter_slice.util")
local bridge = require("hunter_slice.bridge")
local overlay = require("hunter_slice.overlay")
local settings = require("hunter_slice.settings")

local CONFIG_PATH = "hunter_slice/config.json"

local DEFAULTS = {
    enabled = true,
    move_mode = false,
    x = 0,
    y = 400,
    width = 300,
    scale = 1.0,
    opacity = 1.0,
    background_opacity = 0.8,
    scan_interval = 0.1,
    show_dps = true,
    show_damage = true,
    show_plot = true,
    show_hr = true,
    highlight_self = false,
    show_only_self = false,
    only_in_hunting_zone = true,
    hide_when_ui_open = false,
    dps_strategy = "RelativeToJoin",
    show_status = true,
    show_raw_attack = true,
    show_elemental_attack = true,
    show_affinity = true,
    npc_names = {
        ["4"] = "Fabius", ["6"] = "Rosso", ["9"] = "Olivia", ["12"] = "Nadia", ["15"] = "Griffin",
        ["17"] = "Kai", ["25"] = "Mina", ["27"] = "Alessa", ["29"] = "Nightmist",
    },
    plot_strategy = "DamagePerSecond",
    plot_sampling_seconds = 10,
    discard_old_plots = false,
    plot_window_seconds = 10,
    map_override = "",
    map_reload = 0,
    debug_logs = false,
    color_self = overlay.DEFAULT_COLORS.self,
    color_player_1 = overlay.DEFAULT_COLORS[0],
    color_player_2 = overlay.DEFAULT_COLORS[1],
    color_player_3 = overlay.DEFAULT_COLORS[2],
    color_player_4 = overlay.DEFAULT_COLORS[3],
    color_npc = overlay.DEFAULT_COLORS.npc,
}

local config = util.merge_config(DEFAULTS, json.load_file(CONFIG_PATH))
if (config.config_version or 0) < 2 then
    config.background_opacity = DEFAULTS.background_opacity
    config.width = DEFAULTS.width
end
config.hide_with_hud = nil
config.font_family = nil
config.config_version = 3
if config.npc_names ~= DEFAULTS.npc_names then
    for id, name in pairs(DEFAULTS.npc_names) do
        if type(config.npc_names[id]) ~= "string" then config.npc_names[id] = name end
    end
end
local function save_config()
    json.dump_file(CONFIG_PATH, config)
end
save_config()

local state = {
    d2d_available = d2d ~= nil and type(d2d.register) == "function",
    defaults = DEFAULTS,
    draw_ms = 0,
    poll_ms = 0,
}

local next_poll = 0

re.on_application_entry("LateUpdateBehavior", function()
    if not config.enabled then return end
    local now = util.now()
    if now < next_poll then return end
    next_poll = now + config.scan_interval

    local started = os.clock()
    local ok, err = pcall(bridge.poll)
    -- os.clock has 1 ms steps under Wine: an average over many samples is still meaningful
    state.poll_ms = state.poll_ms * 0.95 + (os.clock() - started) * 1000 * 0.05
    if not ok then
        state.last_error = util.text(err)
        util.log_once("poll:" .. state.last_error, "reading the backend failed: " .. state.last_error)
    end
end)

local drag = nil

local function handle_drag()
    if not config.move_mode then
        drag = nil
        return
    end
    local ok, mouse = pcall(imgui.get_mouse)
    local ok_down, down = pcall(imgui.is_mouse_down, 0)
    if not ok or not ok_down or mouse == nil then return end

    if down then
        if drag == nil then
            local b = overlay.bounds
            if mouse.x >= b.x and mouse.x <= b.x + b.w and mouse.y >= b.y and mouse.y <= b.y + b.h then
                drag = { dx = mouse.x - config.x, dy = mouse.y - config.y }
            else
                drag = false
            end
        elseif drag then
            config.x = math.floor(mouse.x - drag.dx)
            config.y = math.floor(mouse.y - drag.dy)
        end
    elseif drag ~= nil then
        if drag then save_config() end
        drag = nil
    end
end

local function should_draw()
    if not config.enabled then return false end
    if config.move_mode then return true end
    local data = bridge.state
    if not bridge.running or data == nil or data.status ~= "ok" then return false end
    if config.hide_when_ui_open and data.hud_open then return false end
    if config.only_in_hunting_zone and not (data.in_hunting_zone or data.in_quest) then return false end
    return true
end

re.on_frame(handle_drag)

if state.d2d_available then
    local NOTICE_SECONDS = 20
    d2d.register(function()
        overlay.reset()
    end, function()
        local unsupported = bridge.state and bridge.state.unsupported_version or ""
        if config.enabled and bridge.running and unsupported ~= "" then
            state.notice_until = state.notice_until or (util.now() + NOTICE_SECONDS)
            if util.now() < state.notice_until then
                pcall(overlay.draw_notice, {
                    "Hunter Slice: game version " .. unsupported .. " is not supported yet",
                    "No address map MonsterHunterWilds." .. unsupported .. ".map found.",
                    "Copy it from HunterPie's Address folder to reframework/data/hunter_slice/maps.",
                }, config)
            end
            return
        end
        if not should_draw() then return end
        local started = os.clock()
        local ok, err = pcall(overlay.draw, bridge.view, config)
        state.draw_ms = state.draw_ms * 0.98 + (os.clock() - started) * 1000 * 0.02
        if not ok then
            state.last_draw_error = util.text(err)
            util.log_once("draw:" .. state.last_draw_error, "draw error: " .. state.last_draw_error)
        end
    end)
else
    util.info("reframework-d2d not found, the overlay is disabled")
end

re.on_draw_ui(function()
    local ok, changed = pcall(settings.draw, config, state)
    if not ok then
        imgui.text_colored("Hunter Slice settings error: " .. util.text(changed), 0xFF5050FF)
        return
    end
    if changed then save_config() end
end)

re.on_config_save(save_config)

util.info("loaded (overlay; the game is read by the C# backend)")

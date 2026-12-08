---@diagnostic disable: undefined-global
local bridge = require("hunter_slice.bridge")
local overlay = require("hunter_slice.overlay")

local settings = {}

local DPS_STRATEGIES = { "RelativeToQuest", "RelativeToJoin", "RelativeToFirstHit" }
local DPS_STRATEGY_LABELS = { "Quest start", "Joining the quest (default)", "First hit" }
local PLOT_STRATEGIES = { "TotalDamage", "DamagePerSecond", "MovingAverageDamagePerSecond" }
local PLOT_STRATEGY_LABELS = { "Total damage", "DPS (default)", "Moving average DPS" }

local HINT = 0xFFB4B4B4
local BAD = 0xFF5050FF

local BOX_PADDING = 8
local TABLE_FLAGS = (1 << 6) | (1 << 7) | (1 << 8) | (1 << 13) | (1 << 16)
local COLOR_SWATCH_FLAGS = (1 << 5) | (1 << 7)

local function begin_box()
    imgui.begin_rect()
    imgui.spacing()
    imgui.indent(BOX_PADDING)
end

local function end_box()
    imgui.unindent(BOX_PADDING)
    imgui.spacing()
    imgui.end_rect(BOX_PADDING / 2)
end

local function tooltip(text)
    if imgui.is_item_hovered() then imgui.set_tooltip(text) end
end

-- config colors are "#AARRGGBB", imgui.color_edit uses 0xAABBGGRR
local function swap_red_blue(value)
    return (value & 0xFF00FF00) | ((value >> 16) & 0xFF) | ((value & 0xFF) << 16)
end

local function argb_to_abgr(hex)
    return swap_red_blue(tonumber((hex or ""):gsub("^#", ""), 16) or 0xFFFFFFFF)
end

local function abgr_to_argb(value)
    return string.format("#%08X", swap_red_blue(value))
end

local COLOR_ENTRIES = {
    { "color_self", "You", overlay.DEFAULT_COLORS.self },
    { "color_player_1", "Player 1", overlay.DEFAULT_COLORS[0] },
    { "color_player_2", "Player 2", overlay.DEFAULT_COLORS[1] },
    { "color_player_3", "Player 3", overlay.DEFAULT_COLORS[2] },
    { "color_player_4", "Player 4", overlay.DEFAULT_COLORS[3] },
    { "color_npc", "Support hunters (NPC)", overlay.DEFAULT_COLORS.npc },
}

local function draw_colors(config)
    local changed = false
    if imgui.begin_table("hunter_slice_colors", 3, TABLE_FLAGS) then
        imgui.table_setup_column("Player")
        imgui.table_setup_column("Color")
        imgui.table_setup_column("Default")
        imgui.table_headers_row()
        for _, entry in ipairs(COLOR_ENTRIES) do
            local key, label, default = entry[1], entry[2], entry[3]
            imgui.table_next_row()

            imgui.table_next_column()
            imgui.text(label)

            imgui.table_next_column()
            local edited, value = imgui.color_edit("##" .. key, argb_to_abgr(config[key] or default),
                COLOR_SWATCH_FLAGS)
            tooltip("click to change the color of the damage bar and plot line")
            if edited then
                config[key] = abgr_to_argb(value)
                changed = true
            end

            imgui.table_next_column()
            if config[key] ~= default then
                if imgui.button("Reset##" .. key) then
                    config[key] = default
                    changed = true
                end
            else
                imgui.text_colored("-", HINT)
            end
        end
        imgui.end_table()
    end
    return changed
end

local DEBUG_COLORS = { [1] = HINT, [2] = BAD }

local function draw_debug(config, state)
    local data = bridge.state
    if data == nil then
        imgui.text_colored("No data from the C# backend yet.", BAD)
    else
        for _, line in ipairs(bridge.load_debug()) do
            local color = DEBUG_COLORS[line[2]]
            if color then imgui.text_colored(line[1], color) else imgui.text(line[1]) end
        end
        imgui.text(string.format("Backend data age: %s ms  status: %s", tostring(bridge.age_ms), tostring(data.status)))
    end
    if state.last_error then imgui.text_colored("Last error: " .. state.last_error, BAD) end
    imgui.text(string.format("Game thread: reading backend %.3f ms (every %.2f s)   drawing %.3f ms per frame   (averages)",
        state.poll_ms or 0, config.scan_interval or 0, state.draw_ms or 0))
    imgui.text(string.format("d2d: %s  font: %s  images: %d (%d failed)",
        state.d2d_available and "yes" or "missing", overlay.status.fonts, overlay.status.images,
        overlay.status.image_errors))
    if state.last_draw_error then imgui.text_colored("Last draw error: " .. state.last_draw_error, BAD) end
end

local WARN = 0xFF22A5F6
local ITEM_WIDTH = 220

local function check(config, key, label, help)
    local changed, value = imgui.checkbox(label, config[key])
    if help then tooltip(help) end
    if changed then config[key] = value end
    return changed
end

local function inverted_check(config, key, label, help)
    local edited, value = imgui.checkbox(label, not config[key])
    if help then tooltip(help) end
    if edited then config[key] = not value end
    return edited
end

local function slider(config, key, label, min, max, format, help)
    imgui.set_next_item_width(ITEM_WIDTH)
    local edited, value = imgui.slider_float(label, config[key], min, max, format or "%.2f")
    if help then tooltip(help) end
    if edited then config[key] = value end
    return edited
end

local function drag(config, key, label, min, max, help)
    imgui.set_next_item_width(ITEM_WIDTH)
    local edited, value = imgui.drag_int(label, config[key], 1, min, max)
    if help then tooltip(help) end
    if edited then config[key] = value end
    return edited
end

local function combo(config, key, label, values, labels, help)
    local index = 2
    for i, value in ipairs(values) do
        if value == config[key] then index = i end
    end
    imgui.set_next_item_width(ITEM_WIDTH)
    local changed, new_index = imgui.combo(label, index, labels)
    if help then tooltip(help) end
    if changed then config[key] = values[new_index] end
    return changed
end

local function reload_maps(config)
    config.map_reload = (config.map_reload or 0) + 1
end

local function draw_status(config, state)
    if not state.d2d_available then
        imgui.text_colored("reframework-d2d is not installed, the overlay cannot be drawn.", BAD)
        imgui.text_colored("Install REFramework D2D (reframework/plugins/reframework-d2d.dll).", HINT)
        return false
    end
    local data = bridge.state
    if not bridge.running then
        imgui.text_colored("The C# backend is not running.", BAD)
        imgui.text_colored("It needs REFramework's csharp-api and reframework/plugins/source/HunterSlice.cs.", HINT)
        return false
    end
    if data.unsupported_version ~= "" then
        local version = data.unsupported_version
        imgui.text_colored("Game version " .. version .. " is not supported yet.", BAD)
        imgui.text_colored("Copy MonsterHunterWilds." .. version .. ".map from HunterPie's Address folder", HINT)
        imgui.text_colored("into reframework/data/hunter_slice/maps, then press Reload maps.", HINT)
        if imgui.button("Reload maps") then
            reload_maps(config)
            return true
        end
        return false
    end
    if data.status ~= "ok" then
        imgui.text_colored(data.message ~= "" and data.message or "Starting...", data.status == "error" and BAD or HINT)
    end
    if data.warning ~= "" then imgui.text_colored(data.warning, WARN) end
    return false
end

local function draw_position(config)
    local changed = false
    if imgui.button(config.move_mode and "Lock position" or "Move overlay") then
        config.move_mode = not config.move_mode
        changed = true
    end
    tooltip("while unlocked the meter is always shown and can be dragged with the mouse")
    if config.move_mode then
        imgui.same_line()
        imgui.text_colored("drag the meter with the mouse", WARN)
    end
    return changed
end

local function draw_visibility(config)
    local changed = false
    changed = inverted_check(config, "only_in_hunting_zone", "Also show in villages and base camps",
        "HunterPie only shows the meter in hunting areas") or changed
    changed = check(config, "hide_when_ui_open", "Hide while a game menu is open",
        "map, item box, quest board and other menus") or changed
    changed = check(config, "show_only_self", "Show only my own row") or changed
    changed = check(config, "highlight_self", "Dim the other players",
        "draws the other rows at half opacity") or changed
    return changed
end

local function draw_graph_options(config)
    local changed = combo(config, "plot_strategy", "Graph shows", PLOT_STRATEGIES, PLOT_STRATEGY_LABELS,
        "Moving average DPS = damage of the last N seconds / N,\n"
        .. "so there is no spike at the start of a hunt")
    if config.plot_strategy == "MovingAverageDamagePerSecond" then
        changed = drag(config, "plot_sampling_seconds", "Average over (s)", 1, 60,
            "length of the moving average window in seconds") or changed
    end
    changed = check(config, "discard_old_plots", "Only show the last seconds of the graph",
        "removes older points, the graph scrolls and the scale follows the recent values") or changed
    if config.discard_old_plots then
        changed = drag(config, "plot_window_seconds", "Visible time (s)", 5, 120) or changed
    end
    return changed
end

local function draw_content(config)
    local changed = false
    changed = check(config, "show_dps", "DPS") or changed
    imgui.same_line()
    changed = check(config, "show_damage", "Total damage") or changed
    imgui.same_line()
    changed = check(config, "show_hr", "Hunter rank (Lv.)") or changed
    imgui.same_line()
    changed = check(config, "show_plot", "DPS graph") or changed

    changed = check(config, "show_status", "Attack and affinity",
        "box next to the weapon icon: raw attack (white), elemental attack (yellow)\n"
        .. "and affinity (violet) of every player, like HunterPie") or changed
    if config.show_status then
        imgui.indent(20)
        changed = check(config, "show_raw_attack", "Raw attack") or changed
        imgui.same_line()
        changed = check(config, "show_elemental_attack", "Elemental attack") or changed
        imgui.same_line()
        changed = check(config, "show_affinity", "Affinity") or changed
        imgui.unindent(20)
    end

    changed = combo(config, "dps_strategy", "DPS counted from", DPS_STRATEGIES, DPS_STRATEGY_LABELS,
        "which time the damage is divided by, same options as HunterPie") or changed
    if config.show_plot then changed = draw_graph_options(config) or changed end
    return changed
end

local LAYOUT_KEYS = { "x", "y", "width", "scale", "opacity", "background_opacity" }

local function draw_appearance(config, state)
    if not imgui.tree_node("Appearance") then return false end
    local changed = false
    changed = slider(config, "scale", "Scale", 0.5, 3.0, "%.2fx", "1.0 = HunterPie size at 1080p") or changed
    changed = drag(config, "width", "Width", 200, 1200) or changed
    changed = slider(config, "opacity", "Opacity", 0.1, 1.0) or changed
    changed = slider(config, "background_opacity", "Background opacity", 0.0, 1.0) or changed
    changed = drag(config, "x", "Position X", -2000, 8000) or changed
    changed = drag(config, "y", "Position Y", -2000, 8000) or changed
    if imgui.button("Reset appearance") then
        for _, key in ipairs(LAYOUT_KEYS) do config[key] = state.defaults[key] end
        changed = true
    end
    imgui.spacing()
    imgui.text("Player colors")
    changed = draw_colors(config) or changed
    imgui.tree_pop()
    return changed
end

local function draw_developer_options(config, state)
    if not imgui.tree_node("Developer options") then return false end
    local changed = false
    changed = slider(config, "scan_interval", "Scan interval (s)", 0.05, 1.0, "%.2f",
        "how often the C# backend reads the game memory (on its own thread)") or changed

    local maps = bridge.state and bridge.state.maps or {}
    local names = { "auto (game version)" }
    local selected = 1
    for i, map in ipairs(maps) do
        names[#names + 1] = map.version
        if map.file == config.map_override then selected = i + 1 end
    end
    imgui.set_next_item_width(ITEM_WIDTH)
    local map_changed, map_index = imgui.combo("Address map", selected, names)
    tooltip("force a map for testing; auto picks the one matching the game version")
    if map_changed then
        config.map_override = map_index == 1 and "" or maps[map_index - 1].file
        changed = true
    end
    imgui.same_line()
    if imgui.button("Reload maps") then
        reload_maps(config)
        changed = true
    end

    changed = check(config, "debug_logs", "Debug logs (re2_framework_log.txt)") or changed
    if imgui.tree_node("Debug info") then
        draw_debug(config, state)
        imgui.tree_pop()
    end
    imgui.tree_pop()
    return changed
end

function settings.draw(config, state)
    if not imgui.tree_node("Hunter Slice") then return false end
    begin_box()

    local changed = check(config, "enabled", "Enabled")
    if config.enabled then
        imgui.same_line()
        imgui.spacing()
        imgui.same_line()
        changed = draw_position(config) or changed
        changed = draw_status(config, state) or changed
        imgui.spacing()
        changed = draw_visibility(config) or changed
        imgui.spacing()
        changed = draw_content(config) or changed
        imgui.spacing()
        changed = draw_appearance(config, state) or changed
        changed = draw_developer_options(config, state) or changed
    end

    end_box()
    imgui.tree_pop()
    return changed
end

return settings

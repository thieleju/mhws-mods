---@diagnostic disable: undefined-global, undefined-doc-name
local util = require("quick_quest_counter.util")
local names = require("quick_quest_counter.names")
local lobby = require("quick_quest_counter.lobby")
local notify = require("quick_quest_counter.notify")
local input = require("quick_quest_counter.input")
local card = require("quick_quest_counter.card")
local nameplate = require("quick_quest_counter.nameplate")

local CONFIG_PATH = "quick_quest_counter/config.json"
local MIN_SEARCH_INTERVAL = 1
local GATE_SAMPLE_FRAMES = 10
local BOX_PADDING = 8

-- Settings ---------------------------------------------------------------------------
local DEFAULTS = {
    enabled = true,
    search_interval = 5,
    only_waiting = true,
    skip_locked = false,         -- hide password-protected quests
    min_host_hr = 0,
    show_names = true,
    card_anchor_x = -100000,
    card_anchor_y = -100000,
    dpad_select = true,
    quick_join = true,
    join_hold_seconds = 1.0,
    pad_combo = input.pad_bit("C_RIGHT"), -- Options/Menu
    key_combo = { 0x11, 0x4A },  -- Ctrl + J
    cards_hidden = false,
    chat_message = true,         -- chat line when cards are shown / hidden
    nameplate_icon_mode = 3,     -- quest icon on lobby nameplates: 1 off, 2 detail view (L1), 3 always
    nameplate_icon_offset = -34, -- horizontal shift of the icon in the normal nameplate view
    toggle_key_combo = { 0x11, 0x48 }, -- Ctrl + H
    toggle_pad_combo = input.pad_bit("L2") | input.pad_bit("R2"),
}

local config = util.merge_config(DEFAULTS, json.load_file(CONFIG_PATH))
config.key_combo = input.sanitize_keys(config.key_combo)
config.toggle_key_combo = input.sanitize_keys(config.toggle_key_combo)
config.pad_combo = math.tointeger(config.pad_combo) or 0
config.toggle_pad_combo = math.tointeger(config.toggle_pad_combo) or 0
config.nameplate_icon_mode = math.tointeger(config.nameplate_icon_mode) or DEFAULTS.nameplate_icon_mode
if config.nameplate_icon_mode < 1 or config.nameplate_icon_mode > #nameplate.MODE_LABELS then
    config.nameplate_icon_mode = DEFAULTS.nameplate_icon_mode
end
local function save_config() json.dump_file(CONFIG_PATH, config) end
save_config()

-- State ------------------------------------------------------------------------------
local state = {
    fatal = nil,
    frame = 0,
    blocked = "loading",
    next_search = 0,
    armed = false,
    seen = {},           -- session_id -> true
    current_ids = {},
    current_count = 0,
    rows = {},           -- latest scan, newest first
    join_target = nil,   -- { session_id, quest_id, quest_name }
    join_queued = false,
    disabled = false,
}

local function card_pause_reason()
    if not config.enabled then return "disabled" end
    return state.blocked or (config.cards_hidden and "hidden") or nil
end

local function waiting(row)
    return not (util.whole(row.started_at) and row.started_at > 0)
end

local function eligible(row)
    if not row.joinable then return false end
    if config.only_waiting and not waiting(row) then return false end
    if config.skip_locked and row.locked then return false end
    if row.host and row.host.hr < config.min_host_hr then return false end
    return true
end

local function as_target(row)
    return { session_id = row.session_id, quest_id = row.quest_id, quest_name = row.quest_name }
end

local function reset_tracking()
    state.armed = false
    state.seen = {}
    state.current_ids = {}
    state.current_count = 0
    state.join_target = nil
    state.join_queued = false
    card.clear()
end

local function sync_cards(rows, baseline)
    local keep = {}
    for index = #rows, 1, -1 do
        local row = rows[index]
        local is_new = not state.seen[row.session_id]
        state.seen[row.session_id] = true
        if eligible(row) then
            keep[row.session_id] = true
            card.upsert(row, is_new and not baseline)
        elseif card.has(row.session_id) and row.free_slots == 0 and waiting(row) then
            card.mark_full(row)
        end
    end
    card.retain(keep)
end

local function process_rows(rows)
    names.refresh_language()
    state.rows = rows
    nameplate.set_rows(rows)
    local ids = {}
    for _, row in ipairs(rows) do ids[row.session_id] = true end
    if state.armed and state.current_count > 0 and #rows > 0 then
        local overlap = false
        for session_id in pairs(ids) do
            if state.current_ids[session_id] then overlap = true break end
        end
        if not overlap then reset_tracking() end
    end
    if card.available() then
        sync_cards(rows, not state.armed)
    else
        for _, row in ipairs(rows) do state.seen[row.session_id] = true end
    end
    state.armed = true
    state.current_ids = ids
    state.current_count = #rows
end

-- Quick join --------------------------------------------------------------------------
local function request_join(target)
    if not lobby.join_available then
        notify.status("Quick join is unavailable in this game version.")
        return
    end
    if target == nil then return end
    state.join_target = target
    if lobby.request.pending then
        state.join_queued = true
        return
    end
    local ok, reason = lobby.start_search("join")
    if not ok then
        if reason and reason:find("busy_or_offline", 1, true) then
            state.join_queued = true
        else
            notify.status("Quick join failed: " .. util.text(reason))
        end
    end
end

local function schedule_next_search(now)
    state.next_search = now + math.max(MIN_SEARCH_INTERVAL, config.search_interval)
end

local function chat(text)
    if not config.chat_message then return end
    local manager = sdk.get_managed_singleton("app.ChatManager")
    if manager then pcall(manager.call, manager, "addSystemLog(System.String)", text) end
end

local function disabled_frame()
    if not state.disabled then
        state.disabled = true
        lobby.discard_pending()
        reset_tracking()
        input.reset_hold()
        input.cancel_binding()
        card.set_progress(nil, 0)
        card.paused = "disabled"
    end
    lobby.update(nil)
end

local function on_frame()
    if not config.enabled then return disabled_frame() end
    if state.disabled then
        state.disabled = false
        state.next_search = 0
        card.paused = card_pause_reason()
    end
    state.frame = state.frame + 1
    local now_clock, now = os.clock(), os.time()
    input.update()

    if card.anchor_changed then
        card.anchor_changed = false
        config.card_anchor_x, config.card_anchor_y = card.anchor_x, card.anchor_y
        save_config()
    end

    local device, value, slot = input.poll_binding()
    if device == "pad" then config[slot or "pad_combo"] = value save_config()
    elseif device == "keys" then config[slot or "key_combo"] = value save_config() end

    local toggle_key = input.keys_pressed("toggle", config.toggle_key_combo)
    if input.binding_device() == nil and (toggle_key or input.pad_combo_pressed(config.toggle_pad_combo)) then
        config.cards_hidden = not config.cards_hidden
        save_config()
        card.paused = card_pause_reason()
        chat(config.cards_hidden and "Quick Quest Counter: OFF" or "Quick Quest Counter: ON")
    end

    if state.frame % GATE_SAMPLE_FRAMES == 0 then
        local previous = state.blocked
        state.blocked = lobby.blocked_reason()
        card.paused = card_pause_reason()
        if state.blocked == "quest" and previous ~= "quest" then
            lobby.discard_pending()
            reset_tracking()
        elseif state.blocked == nil and previous ~= nil then
            state.next_search = math.min(state.next_search, now + 2)
        end
    end

    local kind, a, b = lobby.update(state.join_target)
    if kind == "monitor" then
        process_rows(a)
        schedule_next_search(now)
    elseif kind == "join" then
        if not a then notify.status("Quick join: " .. util.text(b)) end
        state.join_target = nil
        schedule_next_search(now)
    elseif kind == "failed" then
        if a == "join" and b ~= "discarded" then notify.status("Quick join: " .. util.text(b)) end
        schedule_next_search(now)
    end

    if state.blocked ~= nil and state.blocked ~= "menu" then
        input.reset_hold()
        return
    end

    local target = state.join_target
    if config.cards_hidden and card.available() then
        input.reset_hold()
        card.set_progress(nil, 0)
        target = nil
    elseif card.available() then
        if config.dpad_select and state.blocked == nil and input.binding_device() == nil then
            local pressed = input.pad_pressed()
            if pressed & input.pad_bit("L_UP") ~= 0 then card.select_delta(-1) end
            if pressed & input.pad_bit("L_DOWN") ~= 0 then card.select_delta(1) end
        end
        local row = card.selected_row()
        target = (row and row.joinable) and as_target(row) or nil
    end
    if config.quick_join and input.binding_device() == nil and input.poll_hold(config, now_clock) and target then
        request_join(target)
    end
    card.set_progress(target and target.session_id or nil, target and input.progress or 0)

    if lobby.request.pending then return end
    if state.join_queued then
        state.join_queued = false
        request_join(state.join_target)
        return
    end
    if state.blocked == nil and now >= state.next_search then
        if not lobby.start_search("monitor") then state.next_search = now + 5 end
    end
end

-- Settings window ---------------------------------------------------------------------
local function slider(label, key, minimum, maximum)
    local changed, value = imgui.slider_int(label, config[key], minimum, maximum)
    if changed then config[key] = value end
    return changed
end

local function checkbox(label, key)
    local changed, value = imgui.checkbox(label, config[key])
    if changed then config[key] = value end
    return changed
end

local HINT_COLOR = 0xFFA0A0A0
local ERROR_COLOR = 0xFF5555FF
local QUEST_TITLE_COLOR = 0xFF4FD8FF  -- same gold as the selected card title
local CELL_GAP = 24                   -- space between shortcut table columns

-- Section title, like split_damage_numbers (no separator: it would run past the box border).
local function heading(title)
    imgui.spacing()
    imgui.spacing()
    imgui.text(title)
end

-- Moves the cursor onto the current line, x pixels right of where the line started.
local function column(line_x, x)
    imgui.same_line()
    local pos = imgui.get_cursor_pos()
    pos.x = line_x + x
    imgui.set_cursor_pos(pos)
end

-- Shortcut table ------------------------------------------------------------------------
local SHORTCUTS = {
    { label = "Show / hide cards", pad = "toggle_pad_combo", keys = "toggle_key_combo" },
    { label = "Quick join (hold)", pad = "pad_combo", keys = "key_combo" },
}

local function combo_text(device, slot)
    if input.binding_slot() == slot then
        return device == "pad" and "Press buttons..." or "Press keys..."
    end
    return device == "pad" and input.pad_name(config[slot]) or input.key_name(config[slot])
end

local function text_width(text) return imgui.calc_text_size(text).x end

-- Width of a "<combo> [Bind] [Clear]" cell: text, then two framed buttons.
local function cell_width(text_w)
    return text_w + 8 + text_width("Cancel") + 16 + 8 + text_width("Clear") + 16
end

-- One cell: combo text (padded to the column's text width), Bind/Cancel, Clear. True when changed.
local function shortcut_cell(line_x, x, text_w, device, slot)
    local binding = input.binding_slot() == slot
    column(line_x, x)
    if binding then imgui.text_colored(combo_text(device, slot), QUEST_TITLE_COLOR)
    else imgui.text(combo_text(device, slot)) end
    column(line_x, x + text_w + 8)
    if binding then
        if imgui.button("Cancel##" .. slot) then input.cancel_binding() end
    elseif imgui.button("Bind##" .. slot) then
        input.begin_binding(device, slot)
    end
    imgui.same_line()
    if imgui.button("Clear##" .. slot) then
        config[slot] = device == "pad" and 0 or {}
        return true
    end
    return false
end

local function draw_shortcuts()
    local label_w, pad_w, keys_w = text_width("Shortcuts"), text_width("Controller"), text_width("Keyboard")
    for _, shortcut in ipairs(SHORTCUTS) do
        label_w = math.max(label_w, text_width(shortcut.label))
        pad_w = math.max(pad_w, text_width(combo_text("pad", shortcut.pad)))
        keys_w = math.max(keys_w, text_width(combo_text("keys", shortcut.keys)))
    end
    local pad_x = label_w + CELL_GAP
    local keys_x = pad_x + cell_width(pad_w) + CELL_GAP

    imgui.spacing()
    imgui.spacing()
    local line_x = imgui.get_cursor_pos().x
    imgui.text("Shortcuts")
    column(line_x, pad_x)
    imgui.text_colored("Controller", HINT_COLOR)
    column(line_x, keys_x)
    imgui.text_colored("Keyboard", HINT_COLOR)

    local changed = false
    for _, shortcut in ipairs(SHORTCUTS) do
        imgui.text(shortcut.label)
        changed = shortcut_cell(line_x, pad_x, pad_w, "pad", shortcut.pad) or changed
        changed = shortcut_cell(line_x, keys_x, keys_w, "keys", shortcut.keys) or changed
    end
    return changed
end

-- Collapsible parts ---------------------------------------------------------------------
local LINE_COLOR = 0x80806E6E  -- imgui's default border color (ABGR)

-- Horizontal line of the given width at the cursor, then a little space below it.
local function hline(width)
    local pos = imgui.get_cursor_screen_pos()
    imgui.draw_list_path_clear()
    imgui.draw_list_path_line_to(Vector2f.new(pos.x, pos.y + 1))
    imgui.draw_list_path_line_to(Vector2f.new(pos.x + width, pos.y + 1))
    imgui.draw_list_path_stroke(LINE_COLOR, false, 1.0)
    imgui.spacing()
end

local function hunter_text(hunter) return "  " .. notify.hunter_line(hunter) end

-- Width of the widest quest block, so every separator line has the same length.
local function lobby_list_width()
    local join_w = text_width("Join") + 16 + 8
    local width = 0
    for _, row in ipairs(state.rows) do
        local title_w = text_width(notify.quest_title(row)) + 8 + text_width("4/4") + join_w
        width = math.max(width, title_w, text_width(notify.detail_line(row)))
        for _, hunter in ipairs(row.hunters) do width = math.max(width, text_width(hunter_text(hunter))) end
    end
    return width
end

-- Quests separated by horizontal lines: title + players + join button, details, hunters.
local lobby_list_drawn = -math.huge  -- os.clock() of the last frame the list header was drawn
local function draw_lobby_quests()
    -- Start collapsed whenever the menu is (re)opened; imgui would otherwise remember it open.
    local now = os.clock()
    if now - lobby_list_drawn > 0.5 then imgui.set_next_item_open(false) end
    lobby_list_drawn = now
    if not imgui.tree_node("Lobby quests (" .. #state.rows .. ")") then return end
    local width = lobby_list_width()
    for index, row in ipairs(state.rows) do
        hline(width)
        imgui.text_colored(notify.quest_title(row), QUEST_TITLE_COLOR)
        imgui.same_line()
        imgui.text(string.format("%d/%d", row.members, row.maximum))
        if row.joinable and lobby.join_available then
            imgui.same_line()
            if imgui.button("Join##" .. index) then request_join(as_target(row)) end
        end
        local detail = notify.detail_line(row)
        if detail ~= "" then imgui.text_colored(detail, HINT_COLOR) end
        for _, hunter in ipairs(row.hunters) do imgui.text(hunter_text(hunter)) end
        imgui.spacing()
    end
    if #state.rows > 0 then hline(width) end
    imgui.tree_pop()
end

local function draw_developer_options()
    if not imgui.tree_node("Developer options") then return false end
    local changed = slider("Scan interval (s)", "search_interval", MIN_SEARCH_INTERVAL, 120)
    changed = slider("Nameplate icon offset", "nameplate_icon_offset", -100, 50) or changed
    imgui.text("Native card: " .. card.status .. (card.error and (" - " .. card.error) or "")
        .. string.format(" | GUI updates: %d | slots built: %d", card.hook_calls, card.built))
    imgui.text("Nameplate icons: " .. nameplate.status .. (nameplate.error and (" - " .. nameplate.error) or ""))
    imgui.text(string.format("Status: %s | listed: %d | cards: %d",
        state.blocked and ("paused (" .. state.blocked .. ")") or (lobby.request.pending and "searching" or "idle"),
        #state.rows, card.available() and #card.visible_list() or 0))
    if state.fatal then imgui.text_colored("Initialization failed: " .. state.fatal, ERROR_COLOR) end
    if lobby.last_error then imgui.text("Last error: " .. lobby.last_error) end
    if imgui.button("Scan now") then state.next_search = 0 end
    imgui.same_line()
    if imgui.button("Rebuild cards") then reset_tracking() state.next_search = 0 end
    imgui.tree_pop()
    return changed
end

-- Settings window -----------------------------------------------------------------------
local function draw_options()
    local changed = false

    heading("Filters")
    local filter_changed = checkbox("Only quests that have not departed yet", "only_waiting")
    filter_changed = checkbox("Hide password-protected quests", "skip_locked") or filter_changed
    filter_changed = slider("Min host HR", "min_host_hr", 0, 999) or filter_changed
    if filter_changed then
        changed = true
        state.next_search = 0
    end

    heading("Behavior")
    local toggled, show = imgui.checkbox("Show quest cards", not config.cards_hidden)
    if toggled then
        config.cards_hidden = not show
        card.paused = card_pause_reason()
        changed = true
    end
    changed = checkbox("Chat message on toggle", "chat_message") or changed
    changed = checkbox("Quick join", "quick_join") or changed
    imgui.same_line()
    imgui.set_next_item_width(160)
    local hold_changed, hold = imgui.slider_float("Hold time (s)", config.join_hold_seconds, 0.3, 3.0, "%.1f")
    if hold_changed then config.join_hold_seconds = hold changed = true end
    if not lobby.join_available then
        imgui.text_colored("Quick join unavailable: required game methods not found.", ERROR_COLOR)
    end
    imgui.text("Quest icon on player nameplates:")
    imgui.same_line()
    imgui.set_next_item_width(220)
    local mode_changed, mode = imgui.combo("##nameplate_icon_mode", config.nameplate_icon_mode, nameplate.MODE_LABELS)
    if mode_changed then config.nameplate_icon_mode = mode changed = true end

    changed = draw_shortcuts() or changed

    imgui.spacing()
    imgui.spacing()
    draw_lobby_quests()
    changed = draw_developer_options() or changed
    return changed
end

local function draw_settings()
    if not imgui.tree_node("Quick Quest Counter") then return end
    imgui.begin_rect()
    imgui.spacing()
    imgui.indent(BOX_PADDING)

    local changed = checkbox("Enabled", "enabled")
    if config.enabled then
        changed = draw_options() or changed
    elseif state.fatal then
        imgui.text_colored("Initialization failed: " .. state.fatal, ERROR_COLOR)
    end

    if changed then save_config() end
    imgui.unindent(BOX_PADDING)
    imgui.spacing()
    imgui.end_rect(BOX_PADDING / 2)
    imgui.tree_pop()
end

local INIT_RETRY_SECONDS = 5
local core_ready, card_ready, nameplate_ready, next_init = false, false, false, 0

local function try_init()
    if not core_ready then
        local ok, err = pcall(function()
            names.init()
            lobby.init()
        end)
        if not ok then
            state.fatal = util.text(err)
            util.log_once("init:" .. state.fatal, "initialization failed (retrying): " .. state.fatal)
            return
        end
        state.fatal, core_ready = nil, true
        util.info("loaded (quick join " .. (lobby.join_available and "available" or "unavailable") .. ")")
    end
    if not card_ready then
        card.error = nil
        local ok, err = pcall(card.init, config)
        if ok then
            card_ready = true
        else
            card.error, card.status = util.text(err), "unavailable (retrying)"
            util.log_once("card:" .. card.error, "native quest card unavailable (retrying): " .. card.error)
        end
    end
    if not nameplate_ready then
        local ok, err = pcall(nameplate.init, config)
        if ok then
            nameplate_ready = true
        else
            nameplate.status = "unavailable (retrying)"
            util.log_once("nameplate:" .. util.text(err), "nameplate icons unavailable (retrying): " .. util.text(err))
        end
    end
end

if config.card_anchor_x > -99999 then
    card.anchor_x, card.anchor_y = config.card_anchor_x, config.card_anchor_y
end
re.on_frame(function()
    if not (core_ready and card_ready and nameplate_ready) then
        local now = os.clock()
        if now >= next_init then
            next_init = now + INIT_RETRY_SECONDS
            try_init()
        end
        if not core_ready then return end
    end
    local frame_ok, frame_err = pcall(on_frame)
    if not frame_ok then util.log_once("frame:" .. util.text(frame_err), "frame error: " .. util.text(frame_err)) end
end)
re.on_draw_ui(draw_settings)

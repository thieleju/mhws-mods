---@diagnostic disable: undefined-global, undefined-doc-name
local util = require("quick_quest_counter.util")
local notify = require("quick_quest_counter.notify")

local card = {}

local GUI_TYPE = "app.GUI020100"
local MAX_ROWS = 5              -- info line + 4 hunters
local MAX_CARDS = 6             -- cards on screen, newest first
local TITLE_BAND = 34           -- title band above the card body
local SCALE_REFRESH_FRAMES = 30
local ICON_CATEGORY_EQUIP = 1   -- app.IconDef.CATEGORY.EQUIP
local ICON_CATEGORY_FACILITY = 2
local OBJECT_TYPE_MATERIAL = 0  -- app.IconDef.OBJECT_TYPE.MATERIAL
local ENEMY_STATE_NORMAL = 0    -- app.IconDef.ENEMY_STATE_TYPE.NORMAL
local GRADE_PURPLE = 0xFFFF6FC8
local SELECTED_TITLE = 0xFF4FD8FF -- warm gold (r=FF g=D8 b=4F)
local DIM_TEXT = 0.9            -- text brightness of unselected cards
local LEFT_TOP = 0              -- via.gui.ControlPoint.LeftTop
local CENTER_TOP = 1
local GLOW = {
    left = -44, top = -36, right = 4, bottom = 6, thickness = 2,
    rgb = 0x40C8FF,
    edge = 0x55, fill = 0x10, -- alpha 0-255
}

local LAYOUT = {
    gap = 12, row_height = 30, padding = 8, min_body = 70,
    icon_y = 14, icon_scale = 0.93, monster_scale = 1.5,
    title_shift = -12,          -- moves icon + title text left into the unused space
    title_icon_x = 15, title_icon_y = 0, title_icon_scale = 1.05, title_text_x = 36,
    hr_width = 40, group_gap = 18, icon_half = 14, icon_gap = 30,
    grade_x = 0, grade_y = 26, grade_size = 12,
}

local MISSION = "PNL_mission00"
local BASE_CHANGE = "PNL_mission00/PNL_baseChange"
local ICON_BASE = "PNL_mission00/PNL_baseChange/PNL_icon_posY/PNL_iconBase"
local TEXT_PANEL = "PNL_mission00/PNL_txt_mission00"
local BASE_PANEL = "PNL_mission00/PNL_baseChange/PNL_base_posY"
local SHOWN_PATHS = { MISSION, BASE_CHANGE, TEXT_PANEL, "PNL_mission00/PNL_baseChange/PNL_icon_posY", ICON_BASE, BASE_PANEL }
local OTHER_PATTERNS = { "PNL_tutorial00", "PNL_commu00", "PNL_important00" }
local RECT_SOURCE = TEXT_PANEL .. "/PNL_count/PNL_ref_RTLS1_00/PNL_icon/rect_iconsize"
local SELECT_PARTS = { "LQS_SelFill", "LQS_SelTop", "LQS_SelBottom", "LQS_SelRight" }

card.status = "not initialized"
card.error = nil
card.hook_calls = 0
card.built = 0
card.paused = "loading"
card.anchor_x, card.anchor_y = nil, nil
card.anchor_changed = false

local methods = util.lazy_methods({
    set_enemy_icon = { "app.IconUtil", "setEnemyIcon",
        { "via.gui.Panel", "app.EnemyDef.ID", "app.IconDef.OBJECT_TYPE", "via.gui.Panel", "via.gui.Panel",
            "app.EnemyDef.ROLE_ID", "app.EnemyDef.LEGENDARY_ID", "app.IconDef.ENEMY_STATE_TYPE" },
        true, "System.Boolean" },
    weapon_icon_type = { "app.IconUtil", "getWeaponIconType", { "app.WeaponDef.TYPE" }, true, "app.IconDef.EQUIP" },
    set_icon_material = { "app.IconUtil", "setIconMaterial",
        { "via.gui.Control", "app.IconDef.CATEGORY", "System.Int32", "app.ColorPreset.TYPE", "System.Single" },
        true, "System.Boolean" },
})
---@type table
local config = nil      -- the mod's settings, set by card.init
local cards = {}        -- card data, cards[1] = newest
local slot_state = {}
local gui = {}
local paused_cleanup_done = false
---@type table
local layout = nil      -- measured from a template card, set before any card is drawn
local progress = { session_id = nil, value = 0 }
local selected = nil    -- session id of the selected card
local list_cache = nil
local hook_owner_checked = {}

local method_cache = setmetatable({}, { __mode = "k" })

local function call(object, signature, ...)
    if object == nil then return nil end
    local per_object = method_cache[object]
    if per_object == nil then
        per_object = {}
        method_cache[object] = per_object
    end
    local method = per_object[signature]
    if method == nil then
        local ok, found = pcall(function() return object:get_type_definition():get_method(signature) end)
        method = ok and found or false
        per_object[signature] = method
    end
    if method then
        local ok, value = pcall(method.call, method, object, ...)
        if ok then return value end
        per_object[signature] = false
    end
    local ok, value = pcall(object.call, object, signature, ...)
    if ok then return value end
    return nil
end

-- GUI helpers -------------------------------------------------------------------
local function child(node, name) return call(node, "getObject(System.String)", name) end

local function resolve(node, path)
    for name in path:gmatch("[^/]+") do
        node = child(node, name)
        if node == nil then return nil end
    end
    return node
end

local function slot_node(st, path)
    local found = st.nodes[path]
    if found == nil then
        found = resolve(st.clone, path) or false
        st.nodes[path] = found
    end
    return found or nil
end

local function set_visible(node, visible)
    if node == nil then return end
    call(node, "set_Visible(System.Boolean)", visible)
    call(node, "set_ForceInvisible(System.Boolean)", not visible)
    if visible then call(node, "set_Play(System.Boolean)", true) end
end

local function get_xy(node)
    local p = call(node, "get_Position()")
    if p == nil then return 0, 0 end
    return p.x, p.y
end

local function set_xy(node, x, y)
    local p = call(node, "get_Position()")
    if p == nil then return end
    p.x, p.y = x, y
    call(node, "set_Position(via.vec3)", p)
end

local function get_scale(node)
    local scale = call(node, "get_Scale()")
    return scale and scale.x or 1
end

local function set_scale(node, s)
    local scale = call(node, "get_Scale()")
    if scale == nil then return end
    scale.x, scale.y = s, s
    call(node, "set_Scale(via.vec3)", scale)
end

local function get_size(node)
    local size = call(node, "get_Size()")
    if size == nil then return nil end
    return size.w, size.h
end

local function set_size(node, w, h)
    local size = call(node, "get_Size()")
    if size == nil then return end
    size.w, size.h = w or size.w, h or size.h
    call(node, "set_Size(via.Size)", size)
end

local function set_color_scale(node, r, g, b, a)
    local color = call(node, "get_ColorScale()")
    if color == nil then return end
    color.x, color.y, color.z, color.w = r, g, b, a
    call(node, "set_ColorScale(via.vec4)", color)
end

local color_type = nil
local function set_color(node, rgba)
    local color = call(node, "get_Color()")
    if color == nil then return end
    color_type = color_type or sdk.find_type_definition("via.Color")
    sdk.set_native_field(color, color_type, "rgba", rgba)
    call(node, "set_Color(via.Color)", color)
end

local function get_color(node)
    local color = call(node, "get_Color()")
    if color == nil then return nil end
    color_type = color_type or sdk.find_type_definition("via.Color")
    local ok, rgba = pcall(sdk.get_native_field, color, color_type, "rgba")
    return ok and math.tointeger(util.integer(rgba)) or nil
end

local function set_font_size(node, size)
    local font = call(node, "get_FontSize()")
    if font == nil then return end
    font.w, font.h = size, size
    call(node, "set_FontSize(via.Size)", font)
end

local function set_text(node, text)
    if node == nil then return end
    call(node, "set_Message(System.String)", text or "")
    set_visible(node, text ~= nil and text ~= "")
end

local function duplicate_into(source, name, parent)
    if source == nil or parent == nil then return nil end
    local copy = call(source, "duplicate(System.String)", name)
    if copy == nil then return nil end
    local current = call(copy, "get_Parent()")
    if current == nil or current:get_address() ~= parent:get_address() then
        call(parent, "addChild(via.gui.PlayObject)", copy)
    end
    call(copy, "set_Name(System.String)", name)
    return copy
end

local function slot_clone(st, source_path, parent_path, name)
    local path = parent_path .. "/" .. name
    local node = slot_node(st, path)
    if node == nil then
        node = duplicate_into(slot_node(st, source_path), name, slot_node(st, parent_path))
        if node then st.nodes[path] = node end
    end
    return node
end

-- Template and slots ---------------------------------------------------------------
local function find_template(scale)
    local pat = call(scale, "get_Child()")
    for _ = 1, 64 do
        if pat == nil then return nil end
        local name = call(pat, "get_Name()")
        if type(name) == "string" and not name:find("^LQS_")
            and resolve(pat, TEXT_PANEL .. "/txt_caption") and resolve(pat, ICON_BASE .. "/PNL_ref_icon00") then
            return pat
        end
        pat = call(pat, "get_Next()")
    end
    return nil
end

local function measure(template)
    local result = {}
    result.pat_x, result.pat_y = get_xy(template)
    result.caption_x, result.caption_y = get_xy(resolve(template, TEXT_PANEL .. "/txt_caption"))
    result.title_x, result.title_y = get_xy(resolve(template, TEXT_PANEL .. "/txt_title"))
    result.title_rgba = get_color(resolve(template, TEXT_PANEL .. "/txt_title"))
    result.caption_rgba = get_color(resolve(template, TEXT_PANEL .. "/txt_caption"))
    result.base_w, result.base_h = get_size(resolve(template, BASE_PANEL .. "/s9g_txtBase"))
    result.mask_w, result.mask_h = get_size(resolve(template, BASE_CHANGE .. "/s9g_AllMask"))
    result.line_w, result.line_h = get_size(resolve(template, ICON_BASE .. "/mat_lineB_CR"))
    result.icon_scale = get_scale(resolve(template, ICON_BASE .. "/PNL_ref_icon00"))
    result.add_scale = get_scale(resolve(template, ICON_BASE .. "/PNL_ref_EM_Add"))
    return result
end

local function build_slot(parent, template, index)
    local clone = duplicate_into(template, "LQS_Card_" .. index, parent)
    if clone == nil then error("duplicating the chat card failed") end
    for _, pattern in ipairs(OTHER_PATTERNS) do set_visible(child(clone, pattern), false) end
    local text_panel = resolve(clone, TEXT_PANEL)
    local caption = text_panel and child(text_panel, "txt_caption")
    local icon_source = resolve(clone, ICON_BASE .. "/PNL_ref_icon00")
    if caption == nil or icon_source == nil then error("card template parts missing") end
    for row = 1, MAX_ROWS do
        if duplicate_into(caption, "LQS_Text_" .. row, text_panel) == nil then error("duplicating row text failed") end
        if row < MAX_ROWS and duplicate_into(icon_source, "LQS_Icon_" .. row, text_panel) == nil then
            error("duplicating row icon failed")
        end
    end
    set_visible(caption, false)
    card.built = card.built + 1
    return clone
end

-- Icons ---------------------------------------------------------------------------------
local function apply_monster_icon(st, target)
    local icon = slot_node(st, ICON_BASE .. "/PNL_ref_icon00")
    local add = slot_node(st, ICON_BASE .. "/PNL_ref_EM_Add")
    for _, name in ipairs({ "PNL_ref_award", "PNL_ref_newMark", "mat_frame_dia", "mat_frame_none" }) do
        set_visible(slot_node(st, ICON_BASE .. "/" .. name), false)
    end
    if target == nil or methods.set_enemy_icon == nil then
        set_visible(icon, false)
        set_visible(add, false)
        return
    end
    local ok, err = pcall(methods.set_enemy_icon.call, methods.set_enemy_icon, nil,
        icon, target.id, OBJECT_TYPE_MATERIAL, nil, add,
        target.role or 0, target.legendary or 0, ENEMY_STATE_NORMAL)
    if not ok then util.log_once("enemy_icon", "card: setEnemyIcon failed: " .. util.text(err)) end
    set_visible(icon, true)
    set_scale(icon, layout.icon_scale * LAYOUT.monster_scale)
    local variant = (target.legendary or 0) ~= 0 or (target.role or 0) ~= 0
    set_visible(add, variant)
    if variant then set_scale(add, layout.add_scale * LAYOUT.monster_scale) end
end

-- Purple grade stars centered below the monster icon.
local function apply_grade(st, grade)
    local text = slot_node(st, ICON_BASE .. "/LQS_Grade")
    if text == nil then
        if grade == nil then return end
        text = slot_clone(st, TEXT_PANEL .. "/LQS_Text_1", ICON_BASE, "LQS_Grade")
        if text == nil then return end
    end
    if grade then
        set_font_size(text, LAYOUT.grade_size)
        set_color(text, GRADE_PURPLE)
        call(text, "set_ControlPoint(via.gui.ControlPoint)", CENTER_TOP)
        call(text, "set_PageAlignment(via.gui.PageAlignment)", CENTER_TOP)
        call(text, "set_LetterAlignment(via.gui.LetterAlignment)", CENTER_TOP)
        set_xy(text, LAYOUT.grade_x, LAYOUT.grade_y)
    end
    set_text(text, grade and string.rep("★", grade) or nil)
end

local quest_icons = nil
local QUEST_TYPE_ALIAS = { SIDESTORY = "MAINSTORY" }

local function enum_int(value)
    if type(value) == "number" then return math.tointeger(value) or value end
    if value == nil then return nil end
    local ok, inner = pcall(function() return value:get_field("value__") end)
    if ok and type(inner) == "number" then return inner end
    return util.integer(value)
end

local function load_quest_icons()
    local result = {}
    local ok, err = pcall(function()
        local definition = sdk.find_type_definition("app.GUI040200")
        local types = definition:get_field("_DispQuestTypes"):get_data(nil)
        local icons = definition:get_field("_DispQuestIconTypes"):get_data(nil)
        if types == nil or icons == nil then error("icon tables not initialized") end
        local by_value = {}
        for index = 0, math.min(types:get_size(), icons:get_size()) - 1 do
            local type_value = enum_int(types:get_element(index))
            local icon_value = enum_int(icons:get_element(index))
            if type_value and icon_value and icon_value >= 0 then by_value[type_value] = icon_value end
        end
        local profile = sdk.find_type_definition("app.HunterProfileDef.QUEST_TYPE")
        for _, member in ipairs(profile:get_fields()) do
            if member:is_static() then
                local icon_value = by_value[util.integer(member:get_data(nil))]
                if icon_value then result[member:get_name()] = icon_value end
            end
        end
    end)
    if not ok then
        util.log_once("quest_icons", "card: quest type icons unavailable: " .. util.text(err))
        return nil
    end
    return result
end

local function quest_type_icon(mission_type)
    if mission_type == nil then return nil end
    quest_icons = quest_icons or load_quest_icons()
    if quest_icons == nil then return nil end
    return quest_icons[mission_type] or quest_icons[QUEST_TYPE_ALIAS[mission_type] or ""]
end

local function apply_title_icon(st, mission_type)
    local icon_id = methods.set_icon_material and quest_type_icon(mission_type) or nil
    local icon = slot_node(st, TEXT_PANEL .. "/LQS_TypeIcon")
    if icon == nil and icon_id then icon = slot_clone(st, TEXT_PANEL .. "/LQS_Icon_1", TEXT_PANEL, "LQS_TypeIcon") end
    local shown = false
    if icon and icon_id then
        local ok, result = pcall(methods.set_icon_material.call, methods.set_icon_material, nil,
            icon, ICON_CATEGORY_FACILITY, icon_id, 0, 1.0)
        shown = ok and result ~= false
        if shown then
            set_xy(icon, layout.title_x + LAYOUT.title_shift + LAYOUT.title_icon_x, layout.title_y + LAYOUT.title_icon_y)
            set_scale(icon, layout.icon_scale * LAYOUT.title_icon_scale)
        end
    end
    set_visible(icon, shown)
    set_xy(slot_node(st, TEXT_PANEL .. "/txt_title"), layout.title_x + LAYOUT.title_shift + (shown and LAYOUT.title_text_x or 0), layout.title_y)
end

local function apply_weapon_icon(icon, weapon)
    if icon == nil then return end
    if weapon == nil or methods.weapon_icon_type == nil or methods.set_icon_material == nil then
        set_visible(icon, false)
        return
    end
    local ok = pcall(function()
        local icon_type = util.integer(methods.weapon_icon_type:call(nil, weapon))
        methods.set_icon_material:call(nil, icon, ICON_CATEGORY_EQUIP, icon_type, 0, 1.0)
    end)
    set_visible(icon, ok)
end

-- Content ----------------------------------------------------------------------------
local TITLE_MAX_CHARS = 25  -- quest name length on the card, "…" when cut

local function info_text(data)
    local row = data.row
    local info = {}
    if row.field_name then info[#info + 1] = row.field_name end
    info[#info + 1] = string.format("%d/%d", row.members, row.maximum)
    info[#info + 1] = notify.progress_label(row)
    if row.locked then info[#info + 1] = "Password" end
    if data.state then info[#info + 1] = data.state end
    return table.concat(info, "   ")
end

local function content_signature(data)
    local row = data.row
    local parts = { row.session_id, row.quest_id, row.quest_name or "", row.level or "", row.quest_type or "", #row.targets,
        config.show_names and 1 or 0 }
    local target = row.targets[1]
    if target then parts[#parts + 1] = target.id .. "/" .. target.role .. "/" .. target.legendary .. "/" .. (target.grade or 0) end
    for _, hunter in ipairs(row.hunters) do
        parts[#parts + 1] = (hunter.name or "?") .. hunter.hr .. "/" .. (hunter.weapon or -1) .. "/" .. (hunter.weapon2 or -1)
    end
    return table.concat(parts, "|")
end

local function scaled_rgba(rgba, factor)
    local r, g, b = rgba & 0xFF, (rgba >> 8) & 0xFF, (rgba >> 16) & 0xFF
    r, g, b = math.floor(r * factor), math.floor(g * factor), math.floor(b * factor)
    return (rgba & 0xFF000000) | (b << 16) | (g << 8) | r
end

local function apply_content(st, data, look)
    local row = data.row
    local dim = look == "dim"
    local title = slot_node(st, TEXT_PANEL .. "/txt_title")
    set_text(title, notify.quest_title(row, TITLE_MAX_CHARS))
    if layout.title_rgba then
        set_color(title, dim and scaled_rgba(layout.title_rgba, DIM_TEXT)
            or (look == "selected" and SELECTED_TITLE or layout.title_rgba))
    end
    set_visible(slot_node(st, TEXT_PANEL .. "/PNL_count"), false)
    apply_title_icon(st, row.quest_type)
    local target = row.targets[1]
    apply_monster_icon(st, target)
    apply_grade(st, target and target.grade or nil)

    local two_weapons = false
    for _, hunter in ipairs(row.hunters) do if hunter.weapon2 ~= nil then two_weapons = true end end
    local text_rgba = layout.caption_rgba and (dim and scaled_rgba(layout.caption_rgba, DIM_TEXT) or layout.caption_rgba)
    local icon1_x = LAYOUT.hr_width + LAYOUT.group_gap + LAYOUT.icon_half
    local name_x = icon1_x + (two_weapons and LAYOUT.icon_gap or 0) + LAYOUT.icon_half + LAYOUT.group_gap
    local icon_scale = layout.icon_scale * LAYOUT.icon_scale
    local line_count = 1 + #row.hunters

    for index = 1, MAX_ROWS do
        local text = slot_node(st, TEXT_PANEL .. "/LQS_Text_" .. index)
        local y = layout.caption_y + (index - 1) * LAYOUT.row_height
        if index <= line_count then
            set_xy(text, layout.caption_x, y)
            if text_rgba then set_color(text, text_rgba) end
        else
            set_text(text, nil)
        end
        if index > 1 then
            local slot = index - 1
            local hunter = row.hunters[slot]
            local name = hunter and config.show_names and hunter.name or nil
            local name_node = name and slot_clone(st, TEXT_PANEL .. "/LQS_Text_" .. index, TEXT_PANEL, "LQS_Name_" .. index)
                or slot_node(st, TEXT_PANEL .. "/LQS_Name_" .. index)
            local icon = slot_node(st, TEXT_PANEL .. "/LQS_Icon_" .. slot)
            local weapon2 = hunter and hunter.weapon2 or nil
            local icon2 = weapon2 and slot_clone(st, TEXT_PANEL .. "/LQS_Icon_" .. slot, TEXT_PANEL, "LQS_Icon2_" .. slot)
                or slot_node(st, TEXT_PANEL .. "/LQS_Icon2_" .. slot)
            if hunter then
                set_text(text, tostring(hunter.hr))
                if name_node and name then
                    set_xy(name_node, layout.caption_x + name_x, y)
                    if text_rgba then set_color(name_node, text_rgba) end
                end
                set_xy(icon, layout.caption_x + icon1_x, y + LAYOUT.icon_y)
                set_scale(icon, icon_scale)
                if icon2 and weapon2 then
                    set_xy(icon2, layout.caption_x + icon1_x + LAYOUT.icon_gap, y + LAYOUT.icon_y)
                    set_scale(icon2, icon_scale)
                end
            end
            set_text(name_node, name)
            apply_weapon_icon(icon, hunter and hunter.weapon or nil)
            apply_weapon_icon(icon2, weapon2)
        end
    end

    local height = math.max(LAYOUT.min_body, line_count * LAYOUT.row_height + LAYOUT.padding)
    if layout.base_h then
        local extra = height - layout.base_h
        set_size(slot_node(st, BASE_PANEL .. "/s9g_txtBase"), nil, height)
        local shade = slot_clone(st, BASE_PANEL .. "/s9g_txtBase", BASE_PANEL, "LQS_Shade_1")
        set_size(shade, nil, height)
        set_visible(shade, true)
        if layout.mask_h then set_size(slot_node(st, BASE_CHANGE .. "/s9g_AllMask"), nil, math.max(0, layout.mask_h + extra)) end
        for _, line_name in ipairs({ "mat_lineB_CR", "mat_lineB_L" }) do
            local node = slot_node(st, ICON_BASE .. "/" .. line_name)
            if node then set_xy(node, (get_xy(node)), height - 2) end
        end
    end
    return height
end

local function apply_progress(st, value)
    if not layout.line_w then return end
    local line = slot_node(st, ICON_BASE .. "/mat_lineB_CR")
    if line == nil then return end
    local active = value > 0
    set_size(line, active and math.max(1, layout.line_w * value) or layout.line_w,
        (layout.line_h or 12) * (active and 1.8 or 1))
    if active then set_color_scale(line, 0.55, 1.0, 0.55, 1) else set_color_scale(line, 1, 1, 1, 1) end
end

local function glow_color(alpha) return (math.floor(alpha) << 24) | GLOW.rgb end

local function set_rect(node, x, y, w, h, rgba)
    if node == nil then return end
    call(node, "set_ControlPoint(via.gui.ControlPoint)", LEFT_TOP)
    set_xy(node, x, y)
    set_size(node, w, h)
    set_scale(node, 1)
    set_color(node, rgba)
end

local function apply_highlight(st, is_selected)
    local fill = slot_node(st, BASE_PANEL .. "/LQS_SelFill")
    if fill == nil then
        if not is_selected then return end
        for _, name in ipairs(SELECT_PARTS) do slot_clone(st, RECT_SOURCE, BASE_PANEL, name) end
        fill = slot_node(st, BASE_PANEL .. "/LQS_SelFill")
        if fill == nil then return end
    end
    local key = is_selected and st.height or false
    if st.highlight_key ~= key then
        st.highlight_key = key
        for _, name in ipairs(SELECT_PARTS) do set_visible(slot_node(st, BASE_PANEL .. "/" .. name), is_selected) end
        if not is_selected then return end
        local left, top = GLOW.left, GLOW.top
        local right = (layout.base_w or 496) + GLOW.right
        local bottom = (st.height or layout.base_h or 70) + GLOW.bottom
        local w, h, t = right - left, bottom - top, GLOW.thickness
        local edge = glow_color(GLOW.edge)
        set_rect(fill, left, top, w, h, glow_color(GLOW.fill))
        set_rect(slot_node(st, BASE_PANEL .. "/LQS_SelTop"), left, top, w, t, edge)
        set_rect(slot_node(st, BASE_PANEL .. "/LQS_SelBottom"), left, bottom - t, w, t, edge)
        set_rect(slot_node(st, BASE_PANEL .. "/LQS_SelRight"), right - t, top, t, h, edge)
    end
end

local function hide_foreign_children(clone)
    local node = call(clone, "get_Child()")
    for _ = 1, 64 do
        if node == nil then return end
        if call(node, "get_Name()") ~= MISSION then set_visible(node, false) end
        node = call(node, "get_Next()")
    end
end

local function show_slot(st)
    set_visible(st.clone, true)
    hide_foreign_children(st.clone)
    for _, path in ipairs(SHOWN_PATHS) do set_visible(slot_node(st, path), true) end
end

local function pause(root)
    if paused_cleanup_done then return end
    paused_cleanup_done = true
    local all = child(root, "PNL_All")
    local index = 1
    while true do  -- slots are built in order, so stop at the first missing one
        local clone = child(all, "LQS_Card_" .. index)
        if clone == nil then break end
        set_visible(clone, false)
        index = index + 1
    end
    slot_state, gui, hook_owner_checked = {}, {}, {}
end

local function refresh_gui(root)
    local address = root:get_address()
    if gui.address ~= address then
        local all = child(root, "PNL_All")
        gui = { address = address, all = all, scale = all and child(all, "PNL_Scale"), refresh = 0 }
        slot_state, hook_owner_checked = {}, {}
    end
    if gui.scale == nil then return false end
    if gui.refresh <= 0 then
        gui.origin_x, gui.origin_y = get_xy(gui.scale)
        gui.factor = get_scale(gui.scale)
        gui.refresh = SCALE_REFRESH_FRAMES
    end
    gui.refresh = gui.refresh - 1
    return true
end

local root_field = nil
local function root_window(owner)
    if root_field == nil then
        root_field = owner:get_field("_RootWindow") ~= nil and "_RootWindow" or "<_RootWindow>k__BackingField"
    end
    return owner:get_field(root_field)
end

local function update(owner)
    local root = root_window(owner)
    if root == nil then card.status = "chat HUD not found" return end

    if card.paused then
        pause(root)
        card.status = "paused (" .. tostring(card.paused) .. ")"
        return
    end
    paused_cleanup_done = false
    if not refresh_gui(root) then card.status = "chat HUD not found" return end

    local shown = card.visible_list()
    if layout == nil then
        local template = find_template(gui.scale)
        if template == nil then card.status = "no card template in the chat HUD yet" return end
        layout = measure(template)
    end

    local now_second = os.time()
    local multiple = #shown > 1
    local y = 0
    for index = 1, math.max(#shown, #slot_state) do
        local data = shown[index]
        local st = slot_state[index]
        if st == nil then
            st = { clone = child(gui.all, "LQS_Card_" .. index) or false, nodes = {} }
            slot_state[index] = st
        end
        if data == nil then
            if not st.hidden then
                if st.clone then set_visible(st.clone, false) end
                st.hidden = true
            end
        else
            if not st.clone then
                local template = find_template(gui.scale)
                if template == nil then card.status = "no card template in the chat HUD yet" return end
                st.clone, st.nodes = build_slot(gui.all, template, index), {}
            end
            if st.hidden ~= false then
                show_slot(st)
                st.hidden = false
            end

            local is_selected = multiple and data.row.session_id == selected
            local look = is_selected and "selected" or (multiple and "dim" or "normal")
            if st.sig ~= data.sig or st.look ~= look then
                st.height = apply_content(st, data, look)
                st.sig, st.look, st.info, st.info_second = data.sig, look, nil, nil
            end
            if st.info_second ~= now_second then
                st.info_second = now_second
                local text = info_text(data)
                if text ~= st.info then
                    set_text(slot_node(st, TEXT_PANEL .. "/LQS_Text_1"), text)
                    st.info = text
                end
            end

            if card.anchor_x == nil then
                card.anchor_x, card.anchor_y = get_xy(slot_node(st, MISSION))
                card.anchor_changed = true
            end
            local px = gui.origin_x + layout.pat_x * gui.factor
            local py = gui.origin_y + (layout.pat_y + y) * gui.factor
            if st.px ~= px or st.py ~= py or st.factor ~= gui.factor then
                set_xy(slot_node(st, MISSION), card.anchor_x, card.anchor_y)
                set_xy(st.clone, px, py)
                set_scale(st.clone, gui.factor)
                st.px, st.py, st.factor = px, py, gui.factor
            end

            apply_highlight(st, is_selected)
            local value = progress.session_id == data.row.session_id and progress.value or 0
            if st.progress ~= value then
                apply_progress(st, value)
                st.progress = value
            end
            y = y + (st.height or layout.base_h or 100) + TITLE_BAND + LAYOUT.gap
        end
    end
    card.status = string.format("active, %d card(s)", #shown)
end

-- Card list ------------------------------------------------------------------------------
function card.available() return methods.ready == true and card.error == nil end

local function invalidate_list() list_cache = nil end

local function find_card(session_id)
    for index, data in ipairs(cards) do
        if data.row.session_id == session_id then return index, data end
    end
    return nil
end

-- The newest MAX_CARDS cards, oldest first (the newest is drawn at the bottom).
-- Expired "Full" cards are dropped.
function card.visible_list()
    local now = os.clock()
    local cache = list_cache
    if cache and (cache.next_expiry == nil or now <= cache.next_expiry) then return cache.list end
    local next_expiry = nil
    for index = #cards, 1, -1 do
        local data = cards[index]
        if data.expires and now > data.expires then
            table.remove(cards, index)
        elseif data.expires and (next_expiry == nil or data.expires < next_expiry) then
            next_expiry = data.expires
        end
    end
    local list, valid = {}, false
    for index = math.min(#cards, MAX_CARDS), 1, -1 do
        local data = cards[index]
        list[#list + 1] = data
        if data.row.session_id == selected then valid = true end
    end
    if not valid then selected = list[#list] and list[#list].row.session_id or nil end
    list_cache = { list = list, next_expiry = next_expiry }
    return list
end

function card.select_delta(delta)
    local list = card.visible_list()
    if #list < 2 then return false end
    local current = #list
    for index, data in ipairs(list) do if data.row.session_id == selected then current = index end end
    selected = list[(current - 1 + delta) % #list + 1].row.session_id
    return true
end

function card.selected_row()
    for _, data in ipairs(card.visible_list()) do
        if data.row.session_id == selected then return data.row end
    end
    return nil
end

-- Adds a card (newest end) or refreshes it in place.
function card.upsert(row, select)
    local _, data = find_card(row.session_id)
    if data then
        data.row = row
        if data.state then data.state, data.expires = nil, nil end
    else
        data = { row = row }
        table.insert(cards, 1, data)
    end
    data.sig = content_signature(data)
    if select then selected = row.session_id end
    invalidate_list()
end

-- Shows "Full" briefly, then the card disappears.
function card.mark_full(row)
    local _, data = find_card(row.session_id)
    if data == nil or data.state == "Full" then return end
    data.row, data.state, data.expires = row, "Full", os.clock() + 8
    data.sig = content_signature(data)
    invalidate_list()
end

function card.retain(keep)
    for index = #cards, 1, -1 do
        local data = cards[index]
        if not keep[data.row.session_id] and data.state ~= "Full" then table.remove(cards, index) end
    end
    invalidate_list()
end

function card.has(session_id) return find_card(session_id) ~= nil end

function card.clear()
    cards, selected = {}, nil
    invalidate_list()
end

function card.set_progress(session_id, value)
    progress.session_id = session_id
    progress.value = value or 0
end

function card.init(cfg)
    config = cfg
    local definition = sdk.find_type_definition(GUI_TYPE)
    local method = definition and definition:get_method("guiUpdate()")
    if method == nil then error("guiUpdate not found on " .. GUI_TYPE) end
    local HOOK_KEY = "qqc_card_update"
    sdk.hook(method, function(args)
        local storage = thread.get_hook_storage()
        storage[HOOK_KEY] = nil
        if card.error then return end
        local address = sdk.to_int64(args[2])
        local valid = hook_owner_checked[address]
        if valid == false then return end
        local owner = sdk.to_managed_object(args[2])
        if valid == nil then
            valid = owner ~= nil and util.type_of(owner) == GUI_TYPE
            hook_owner_checked[address] = valid
        end
        if valid and owner then storage[HOOK_KEY] = owner end
    end, function(retval)
        local storage = thread.get_hook_storage()
        local owner = storage[HOOK_KEY]
        if owner then
            storage[HOOK_KEY] = nil
            card.hook_calls = card.hook_calls + 1
            local ok, err = pcall(update, owner)
            if not ok then
                card.error = util.text(err)
                card.status = "stopped after error"
                util.info("card: stopped after error: " .. card.error)
            end
        end
        return retval
    end)
    methods.ready = true
    card.status = "waiting for the chat HUD"
end

return card

---@diagnostic disable: undefined-global
local overlay = {}

local GRAY = 0x3A3E40
local GRAY_200 = 0x1D2022
local GRAY_300 = 0x191C1E
local WHITE = 0xFFFFFF
local WHITE_50 = 0xE9EAEA
local WHITE_100 = 0xD3D4D5
local WHITE_400 = 0x929495
local WHITE_500 = 0x7C7E80
local GREEN = 0x1ACA65
local YELLOW = 0xF6A522
local LIGHT_VIOLET_300 = 0xB085FF
local RED = 0xF41162
local DESIGN_BORDER = 0x50FFFFFF

overlay.DEFAULT_COLORS = {
    self = "#FFA74FFF",
    [0] = "#FFF24891",
    [1] = "#FF50C5B7",
    [2] = "#FF49CFF5",
    [3] = "#FFFF8040",
    npc = "#FFEBD5FF",
}

local WEAPON_ICONS = {
    [0] = "greatsword", [1] = "swordandshield", [2] = "dualblades", [3] = "longsword",
    [4] = "hammer", [5] = "huntinghorn", [6] = "lance", [7] = "gunlance", [8] = "switchaxe",
    [9] = "chargeblade", [10] = "insectglaive", [11] = "bow", [12] = "heavybowgun",
    [13] = "lightbowgun",
}

overlay.status = { fonts = "not loaded", images = 0, image_errors = 0 }

overlay.bounds = { x = 0, y = 0, w = 0, h = 0 }

local opacity = 1

local function argb(rgb, alpha)
    local a = math.floor(math.max(0, math.min(1, (alpha or 1) * opacity)) * 255 + 0.5)
    return (a << 24) | (rgb & 0xFFFFFF)
end

local function parse_hex(text, fallback)
    local hex = type(text) == "string" and text:match("^#(%x%x%x%x%x%x%x%x)$")
    if not hex then return parse_hex(fallback) end
    local value = tonumber(hex, 16)
    return value & 0xFFFFFF, ((value >> 24) & 0xFF) / 255
end

local function channels(rgb)
    return (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF
end

local function scale_rgb(rgb, factor)
    local r, g, b = channels(rgb)
    return (math.floor(r * factor + 0.5) << 16) | (math.floor(g * factor + 0.5) << 8) | math.floor(b * factor + 0.5)
end

local function to_hsl(rgb)
    local r, g, b = channels(rgb)
    r, g, b = r / 255, g / 255, b / 255
    local min, max = math.min(r, g, b), math.max(r, g, b)
    local delta = max - min
    local h, s
    local l = (max + min) / 2
    if math.abs(delta) < 0.00001 then
        h, s = 0, 0
    else
        s = l < 0.5 and delta / (max + min) or delta / (2 - max - min)
        local dr = ((max - r) / 6 + delta / 2) / delta
        local dg = ((max - g) / 6 + delta / 2) / delta
        local db = ((max - b) / 6 + delta / 2) / delta
        if math.abs(r - max) < 0.00001 then
            h = db - dg
        elseif math.abs(g - max) < 0.00001 then
            h = 1 / 3 + dr - db
        else
            h = 2 / 3 + dg - dr
        end
        if h < 0 then h = h + 1 end
        if h > 1 then h = h - 1 end
    end
    return h * 360, s * 100, l * 100
end

local function from_hsl(hue, saturation, light)
    local function hue_to_rgb(v1, v2, vh)
        if vh < 0 then vh = vh + 1 end
        if vh > 1 then vh = vh - 1 end
        if 6 * vh < 1 then return v1 + (v2 - v1) * 6 * vh end
        if 2 * vh < 1 then return v2 end
        if 3 * vh < 2 then return v1 + (v2 - v1) * (2 / 3 - vh) * 6 end
        return v1
    end
    local h, s, l = hue / 360, saturation / 100, light / 100
    local r, g, b
    if math.abs(s) < 0.00001 then
        r, g, b = l, l, l
    else
        local v2 = l < 0.5 and l * (1 + s) or l + s - s * l
        local v1 = 2 * l - v2
        r = hue_to_rgb(v1, v2, h + 1 / 3)
        g = hue_to_rgb(v1, v2, h)
        b = hue_to_rgb(v1, v2, h - 1 / 3)
    end
    local function byte(v) return math.floor(v * 255 + 0.5) end
    return (byte(r) << 16) | (byte(g) << 8) | byte(b)
end

local analogous_cache = {}
local function analogous(rgb)
    local cached = analogous_cache[rgb]
    if cached then return cached end
    local h, s, l = to_hsl(rgb)
    -- C# % keeps the sign; a negative hue is wrapped by HueToRgb
    h = math.fmod(h - 41.5, 360)
    cached = from_hsl(h, s, l)
    analogous_cache[rgb] = cached
    return cached
end

-- d2d only loads custom fonts given as a path relative to reframework/fonts
local FONT_FILES = {
    regular = "hunter_slice/WorkSans.ttf",
    medium = "hunter_slice/WorkSans-Medium.ttf",
    semibold = "hunter_slice/WorkSans-SemiBold.ttf",
}
local fonts = {}

local function get_font(size, weight)
    weight = FONT_FILES[weight] and weight or "regular"
    size = math.max(4, math.floor(size * 2 + 0.5) / 2)
    local key = weight .. size
    local font = fonts[key]
    if font == nil then
        local ok, created = pcall(d2d.Font.new, FONT_FILES[weight], size, false, false)
        if not ok or created == nil then
            ok, created = pcall(d2d.Font.new, "Segoe UI", size, weight == "semibold", false)
            overlay.status.fonts = "fallback (" .. FONT_FILES[weight] .. " failed)"
        elseif overlay.status.fonts == "not loaded" then
            overlay.status.fonts = "Work Sans (reframework/fonts/hunter_slice)"
        end
        font = ok and created or false
        fonts[key] = font
    end
    return font or nil
end

local images = {}
local function get_image(name)
    local image = images[name]
    if image == nil then
        local ok, created = pcall(d2d.Image.new, "hunter_slice/" .. name .. ".png")
        if ok and created then
            local ok_size, w, h = pcall(function() return created:size() end)
            image = { handle = created, w = ok_size and w or 64, h = ok_size and h or 64 }
            overlay.status.images = overlay.status.images + 1
        else
            image = false
            overlay.status.image_errors = overlay.status.image_errors + 1
        end
        images[name] = image
    end
    return image or nil
end

local measure_cache = {}
local measure_count = 0

function overlay.reset()
    fonts = {}
    images = {}
    measure_cache = {}
    measure_count = 0
    overlay.status = { fonts = "not loaded", images = 0, image_errors = 0 }
end
local function measure(font, text)
    if measure_count > 2000 then
        measure_cache = {}
        measure_count = 0
    end
    local by_font = measure_cache[font]
    if by_font == nil then
        by_font = {}
        measure_cache[font] = by_font
    end
    local size = by_font[text]
    if size == nil then
        local ok, w, h = pcall(font.measure, font, text)
        size = { ok and w or #text * 6, ok and h or 12 }
        by_font[text] = size
        measure_count = measure_count + 1
    end
    return size[1], size[2]
end

local ASCENT = 0.78 -- approximate baseline position inside a Work Sans line box

local function measure_runs(runs, s)
    local width, height = 0, 0
    for _, run in ipairs(runs) do
        local font = get_font(run[2] * s, run[3])
        if font then
            local w, h = measure(font, run[1])
            run.font, run.w, run.h = font, w + (run.gap or 0) * s, h
            width = width + run.w
            if h > height then height = h end
        end
    end
    return width, height
end

local function draw_runs(runs, x, baseline)
    for _, run in ipairs(runs) do
        if run.font then
            d2d.text(run.font, run[1], x, baseline - run.h * ASCENT, argb(run[4], run[5]))
            x = x + run.w
        end
    end
end

local function trim_to_width(font, text, max_width)
    if max_width <= 0 then return "" end
    if measure(font, text) <= max_width then return text end
    local chars = {}
    for char in text:gmatch("[%z\1-\127\194-\244][\128-\191]*") do chars[#chars + 1] = char end
    for n = #chars - 1, 0, -1 do
        local candidate = table.concat(chars, "", 1, n) .. "…"
        if measure(font, candidate) <= max_width then return candidate end
    end
    return ""
end

local function format_n0(value)
    local text = tostring(math.floor((value or 0) + 0.5))
    local sign, digits = text:match("^(-?)(%d+)$")
    if not digits then return text end
    digits = digits:reverse():gsub("(%d%d%d)", "%1,"):reverse():gsub("^,", "")
    return sign .. digits
end

local function format_capped(value)
    if value > 9999 then return format_n0(9999) .. "+" end
    return format_n0(value)
end

local function format_shortest(value)
    if value == math.floor(value) and math.abs(value) < 1e15 then return string.format("%d", value) end
    for digits = 15, 17 do
        local text = string.format("%." .. digits .. "g", value)
        if tonumber(text) == value then return text end
    end
    return tostring(value)
end

local function format_hms(seconds)
    seconds = math.max(0, math.floor(seconds or 0))
    return string.format("%02d:%02d:%02d", (seconds // 3600) % 24, (seconds // 60) % 60, seconds % 60)
end

-- the d2d Lua API has no gradients, so they are drawn in slices
local MAX_GRADIENT_SLICES = 24
local GRADIENT_END = 1.2

local function gradient(x, y, w, h, rgb, alpha, vertical, slice)
    local length = vertical and h or w
    local count = math.max(1, math.min(MAX_GRADIENT_SLICES, math.floor(length / slice)))
    local step = length / count
    for i = 0, count - 1 do
        local t = (i + 0.5) / count / GRADIENT_END
        local color = argb(scale_rgb(rgb, t), alpha * t)
        if vertical then
            d2d.fill_rect(x, y + i * step, w, step + 0.5, color)
        else
            d2d.fill_rect(x + i * step, y, step + 0.5, h, color)
        end
    end
end

local function icon(name, x, y, box_w, box_h)
    local image = get_image(name)
    if not image then return end
    local factor = math.min(box_w / image.w, box_h / image.h)
    local w, h = image.w * factor, image.h * factor
    d2d.image(image.handle, x + (box_w - w) / 2, y + (box_h - h) / 2, w, h)
end

-- Work Sans has no ▴/▾ glyphs, so they are drawn as lines
local function triangle(x, top, width, height, up, color)
    local rows = math.max(2, math.floor(height + 0.5))
    for i = 0, rows - 1 do
        local t = (i + 0.5) / rows
        local fraction = up and t or (1 - t)
        local half = width / 2 * fraction
        local y = top + i + 0.5
        d2d.line(x + width / 2 - half, y, x + width / 2 + half, y, 1, color)
    end
end

local function color_for(config, slot)
    local key, default
    if slot == "self" then
        key, default = "color_self", overlay.DEFAULT_COLORS.self
    elseif type(slot) == "number" and slot >= 0 and slot <= 3 then
        key, default = "color_player_" .. (slot + 1), overlay.DEFAULT_COLORS[slot]
    else
        key, default = "color_npc", overlay.DEFAULT_COLORS.npc
    end
    return parse_hex(config[key], default)
end

local STATUS_OPACITY = 0.6

local function draw_status(ctx, config, x, top, inner_h, s)
    if not config.show_status or ctx.is_npc then return 0 end
    local raw, elemental, affinity = ctx.raw_attack, ctx.elemental_attack, ctx.affinity
    if raw == nil and elemental == nil and affinity == nil then return 0 end
    local base_font = get_font(10 * s, "regular")
    if not base_font then return 0 end

    local avail_h = inner_h - 10 * s - 2 * s - 4 * s

    local lines = {}
    if raw ~= nil and config.show_raw_attack then
        lines[#lines + 1] = { format_capped(raw), WHITE }
    end
    if raw ~= nil and config.show_elemental_attack then
        lines[#lines + 1] = { format_capped(elemental or 0), YELLOW }
    end
    local stack_w, stack_h = 0, 0
    for _, line in ipairs(lines) do
        local w, h = measure(base_font, line[1])
        line.w, line.h = w, h
        stack_w = math.max(stack_w, w)
        stack_h = stack_h + h
    end
    local k0 = 1
    if stack_w > 0 then k0 = math.min(1, 24 * s / stack_w, avail_h / stack_h) end

    local affinity_text = (affinity ~= nil and config.show_affinity) and (format_shortest(affinity) .. "%") or nil
    local aff_w, aff_h, k1 = 0, 0, 1
    if affinity_text then
        aff_w, aff_h = measure(base_font, affinity_text)
        k1 = math.min(1, 24 * s / aff_w, avail_h / aff_h)
    end

    local col0_w = stack_w > 0 and (stack_w * k0 + 5 * s) or 0
    local col1_w = aff_w * k1
    local grid_w = col0_w + col1_w
    local column = grid_w / 2
    local box_w = grid_w + 2 * 2 * s + 2 * s
    local box_top = top + 5 * s
    local box_h = inner_h - 10 * s
    local radius = 5 * s
    d2d.fill_rounded_rect(x, box_top, box_w, box_h, radius, radius, argb(GRAY_200, STATUS_OPACITY))

    local content_x = x + 1 * s + 2 * s
    local content_top = box_top + 1 * s + 2 * s
    if stack_w > 0 then
        local font = get_font(10 * s * k0, "regular")
        local vb_w, vb_h = stack_w * k0, stack_h * k0
        local y = content_top + (avail_h - vb_h) / 2
        for _, line in ipairs(lines) do
            local lw = line.w * k0
            d2d.text(font, line[1], content_x + (column - 5 * s - vb_w) / 2 + (vb_w - lw) / 2, y, argb(line[2]))
            y = y + line.h * k0
        end
    end
    if affinity_text then
        local font = get_font(10 * s * k1, "regular")
        local vb_w, vb_h = aff_w * k1, aff_h * k1
        d2d.text(font, affinity_text, content_x + column + (column - vb_w) / 2,
            content_top + (avail_h - vb_h) / 2, argb(LIGHT_VIOLET_300))
    end
    return box_w
end

local function draw_header(view, x, y, w, h, s)
    icon("stopwatch", x + 5 * s, y + 5 * s, 18 * s, 18 * s)
    local runs = { { format_hms(view.time_elapsed), 13, "regular", WHITE_100 } }
    local _, th = measure_runs(runs, s)
    draw_runs(runs, x + 28 * s, y + (h - th) / 2 + th * ASCENT)

    if (view.max_deaths or 0) > 0 then
        local deaths = { { string.format("%d/%d", view.deaths or 0, view.max_deaths), 13, "regular", WHITE_100 } }
        local dw, dh = measure_runs(deaths, s)
        local text_x = x + w - 5 * s - dw
        draw_runs(deaths, text_x, y + (h - dh) / 2 + dh * ASCENT)
        icon("skull", text_x - 23 * s, y + 5 * s, 18 * s, 18 * s)
    end
end

local function draw_player(ctx, config, x, y, w, h, s)
    local rgb, alpha = color_for(config, ctx.color_slot)
    local row_opacity = (config.highlight_self and not ctx.is_user) and 0.5 or 1

    d2d.fill_rect(x, y, w, 1, argb(GRAY))
    local top = y + 1
    local inner_h = h - 1

    local bar_w = w * math.max(0, math.min(100, ctx.percentage or 0)) / 100
    if bar_w >= 1 then
        local layer_alpha = alpha * 0.25 * row_opacity
        gradient(x, top, bar_w, inner_h, analogous(rgb), layer_alpha, true, 3 * s)
        gradient(x, top, bar_w, inner_h, rgb, layer_alpha, false, 3 * s)
    end

    local saved_opacity = opacity
    opacity = opacity * row_opacity

    local weapon = WEAPON_ICONS[ctx.weapon]
    if weapon then icon(weapon, x + 2 * s, top + 8 * s, 26 * s, inner_h - 16 * s) end

    local right = x + w - 2 * s
    local dps_runs = { { "DPS", 10, "semibold", WHITE_400 }, { " ", 10, "semibold", WHITE_400, gap = 2 },
        { string.format("%.1f", ctx.dps or 0), 12, "medium", WHITE_50 }, { "/s", 9, "regular", WHITE_400 } }
    local dmg_runs = { { "DMG", 10, "semibold", WHITE_400 }, { " ", 10, "semibold", WHITE_400, gap = 2 },
        { format_n0(ctx.damage), 12, "medium", WHITE_50 } }
    local dps_w, dps_h = 0, 0
    local dmg_w, dmg_h = 0, 0
    if config.show_dps then dps_w, dps_h = measure_runs(dps_runs, s) end
    if config.show_damage then dmg_w, dmg_h = measure_runs(dmg_runs, s) end
    local values_w = math.max(dps_w, dmg_w)
    local half = inner_h / 2
    if config.show_dps then
        draw_runs(dps_runs, right - dps_w, top + (half - dps_h) / 2 + dps_h * ASCENT)
    end
    if config.show_damage then
        draw_runs(dmg_runs, right - dmg_w, top + half + (half - dmg_h) / 2 + dmg_h * ASCENT)
    end

    local pct = math.max(0, ctx.percentage or 0)
    local decimals = math.max(0, math.floor(pct % 1 * 100))
    local pct_runs = { { string.format("%d", math.floor(pct)), 13, "medium", WHITE },
        { string.format(".%02d%%", decimals), 11, "regular", WHITE_500 } }
    local pct_w, pct_h = measure_runs(pct_runs, s)
    local arrow_w, arrow_h = 7 * s, 5 * s
    local arrow_gap = 3 * s
    local pct_x = right - values_w - 2 * s - 5 * s - pct_w
    local arrow_x = pct_x - arrow_gap - arrow_w
    local pct_baseline = top + (inner_h - pct_h) / 2 + pct_h * ASCENT
    draw_runs(pct_runs, pct_x, pct_baseline)
    local digit_center = pct_baseline - pct_h * ASCENT * 0.36
    triangle(arrow_x, digit_center - arrow_h / 2, arrow_w, arrow_h, ctx.is_increasing,
        argb(ctx.is_increasing and GREEN or RED))
    pct_x = arrow_x

    local status_w = draw_status(ctx, config, x + 30 * s, top, inner_h, s)

    local name_x = x + 30 * s + status_w
    local name_w = pct_x - name_x - 4 * s
    local level_h = 0
    if config.show_hr then
        local level_runs = { { "Lv.", 10, "semibold", WHITE_400 }, { " ", 10, "regular", WHITE_50 },
            { tostring(ctx.hunter_rank or 0), 10, "regular", WHITE_50 } }
        local _, lh = measure_runs(level_runs, s)
        level_h = lh
        draw_runs(level_runs, name_x, top + 5 * s + lh * ASCENT)
    end
    local name_font = get_font(14 * s, "regular")
    if name_font then
        local name = trim_to_width(name_font, ctx.name or "?", name_w)
        local _, nh = measure(name_font, name ~= "" and name or "A")
        local area_top = top + 5 * s + level_h
        local area_h = inner_h - 10 * s - level_h
        d2d.text(name_font, name, name_x, area_top + (area_h - nh) / 2, argb(WHITE_50))
    end

    opacity = saved_opacity
end

local function nice_step(max_value, lines)
    local raw = max_value / lines
    local magnitude = 10 ^ math.floor(math.log(raw, 10))
    for _, factor in ipairs({ 1, 2, 2.5, 5, 10 }) do
        if raw <= factor * magnitude then return factor * magnitude end
    end
    return 10 * magnitude
end

local function format_axis(value, config)
    if config.plot_strategy == "TotalDamage" then
        return string.format("%d", math.floor(value + 0.5))
    end
    return string.format("%.2f/s", value)
end

local PLOT_STEP = 3
local FILL_EVERY = 4

local function project_plot(ctx, plot, min_x, span, max_y, chart_x, chart_w, chart_bottom, chart_h, s)
    local count = #plot
    local key = string.format("%d|%s|%s|%s|%s|%s|%s|%s", count, plot[count - 1], plot[count], min_x,
        max_y, chart_x, chart_w, chart_bottom)
    local cache = ctx.plot_cache
    if cache and cache.key == key then return cache.points end

    local points = {}
    local step = PLOT_STEP * s
    local last_x = -math.huge
    for i = 1, count - 1, 2 do
        local sx = chart_x + (plot[i] - min_x) / span * chart_w
        if sx - last_x >= step or i == count - 1 then
            last_x = sx
            points[#points + 1] = sx
            points[#points + 1] = chart_bottom - math.min(plot[i + 1], max_y) / max_y * chart_h
        end
    end
    ctx.plot_cache = { key = key, points = points }
    return points
end

local function draw_plot(view, rows, config, x, y, w, h, s)
    local axis_font = get_font(11 * s, "regular")
    local max_y = math.max(5, view.max_plot_value or 5) * 1.15
    local step = nice_step(max_y, 4)

    local label_w = 0
    if axis_font then
        local value = 0
        while value <= max_y do
            label_w = math.max(label_w, (measure(axis_font, format_axis(value, config))))
            value = value + step
        end
    end
    local chart_x = x + label_w + 6 * s
    local chart_w = w - (chart_x - x) - 4 * s
    local chart_top = y + 6 * s
    local chart_h = h - 12 * s
    local chart_bottom = chart_top + chart_h
    if chart_w < 10 or chart_h < 10 then return end

    local value = 0
    while value <= max_y do
        local ly = chart_bottom - value / max_y * chart_h
        -- one solid line at half alpha looks like StrokeDashArray 2 and is a single call
        d2d.line(chart_x, ly, chart_x + chart_w, ly, 1, argb(GRAY, 0.5))
        if axis_font then
            local text = format_axis(value, config)
            local tw, th = measure(axis_font, text)
            d2d.text(axis_font, text, chart_x - 4 * s - tw, ly - th / 2, argb(WHITE_500))
        end
        value = value + step
    end

    local min_x, max_x = math.huge, -math.huge
    for _, ctx in ipairs(rows) do
        local plot = ctx.plot
        if plot and #plot >= 2 then
            min_x = math.min(min_x, plot[1])
            max_x = math.max(max_x, plot[#plot - 1])
        end
    end
    if max_x <= min_x then return end
    local span = max_x - min_x

    for _, ctx in ipairs(rows) do
        local plot = ctx.plot
        if plot and #plot >= 4 then
            local rgb, alpha = color_for(config, ctx.color_slot)
            local fill = argb(analogous(rgb), alpha * 0.12)
            local stroke = argb(rgb, alpha)
            local points = project_plot(ctx, plot, min_x, span, max_y, chart_x, chart_w, chart_bottom,
                chart_h, s)
            local n = #points
            for i = 3, n, 2 do
                d2d.line(points[i - 2], points[i - 1], points[i], points[i + 1], 1 * s, stroke)
            end
            local i = 1
            while i < n - 1 do
                local j = math.min(i + 2 * FILL_EVERY, n - 1)
                local px, py, sx, sy = points[i], points[i + 1], points[j], points[j + 1]
                d2d.fill_quad(px, py, sx, sy, sx, chart_bottom, px, chart_bottom, fill)
                i = j
            end
        end
    end
end

function overlay.draw(view, config)
    opacity = config.opacity or 1
    local s = config.scale or 1
    local x, y = config.x, config.y
    local w = (config.width or 300) * s
    local background = config.background_opacity or 0.8

    local rows = {}
    for _, ctx in ipairs(view.players) do
        if ctx.is_user or not config.show_only_self then rows[#rows + 1] = ctx end
    end

    local header_h = 28 * s
    local row_h = 40 * s
    local body_h = math.max(1, #rows) * row_h + 1
    local panel_h = header_h + body_h
    local radius = 5 * s

    d2d.fill_rounded_rect(x, y, w, panel_h, radius, radius, argb(GRAY_200, background))
    d2d.fill_rounded_rect(x, y, w, header_h, radius, radius, argb(0x000000, background * (1 - GRAY_300 % 256 / (GRAY_200 % 256))))
    draw_header(view, x + 1, y + 1, w - 2, header_h - 1, s)

    local row_y = y + header_h
    if #rows == 0 then
        local font = get_font(12 * s, "regular")
        if font then
            local text = "Waiting for party data..."
            local _, th = measure(font, text)
            d2d.fill_rect(x + 1, row_y, w - 2, 1, argb(GRAY))
            d2d.text(font, text, x + 10 * s, row_y + (row_h - th) / 2, argb(WHITE_500))
        end
    else
        for _, ctx in ipairs(rows) do
            draw_player(ctx, config, x + 1, row_y, w - 2, row_h, s)
            row_y = row_y + row_h
        end
    end
    d2d.rounded_rect(x + 0.5, y + 0.5, w - 1, panel_h - 1, radius, radius, 1, argb(GRAY))

    local total_h = panel_h + 1
    if config.show_plot and #rows > 0 then
        local plot_y = y + panel_h + 2
        local plot_h = (120 + 4) * s + 2
        d2d.fill_rounded_rect(x, plot_y, w, plot_h, radius, radius, argb(GRAY_300, background))
        d2d.rounded_rect(x + 0.5, plot_y + 0.5, w - 1, plot_h - 1, radius, radius, 1, argb(GRAY))
        draw_plot(view, rows, config, x + 1 + 2 * s, plot_y + 1 + 2 * s, w - 2 - 4 * s, 120 * s, s)
        total_h = panel_h + 2 + plot_h + 1
    end

    overlay.bounds = { x = x, y = y, w = w, h = total_h }
    if config.move_mode then
        d2d.outline_rect(x - 2, y - 2, w + 4, total_h + 4, 1, DESIGN_BORDER)
    end
end

function overlay.draw_notice(lines, config)
    opacity = 1
    local s = config.scale or 1
    local title_font = get_font(13 * s, "semibold")
    local text_font = get_font(12 * s, "regular")
    if not title_font or not text_font then return end
    local pad = 10 * s
    local width, height = 0, pad
    local measured = {}
    for i, line in ipairs(lines) do
        local font = i == 1 and title_font or text_font
        local w, h = measure(font, line)
        measured[i] = { font = font, text = line, h = h }
        width = math.max(width, w)
        height = height + h + 3 * s
    end
    width, height = width + pad * 2, height + pad - 3 * s
    local x, y = config.x, config.y
    local radius = 5 * s
    d2d.fill_rounded_rect(x, y, width, height, radius, radius, argb(GRAY_300, 0.9))
    d2d.fill_rect(x, y + radius, 3 * s, height - radius * 2, argb(RED))
    d2d.rounded_rect(x + 0.5, y + 0.5, width - 1, height - 1, radius, radius, 1, argb(GRAY))
    local ty = y + pad
    for i, line in ipairs(measured) do
        d2d.text(line.font, line.text, x + pad, ty, argb(i == 1 and RED or WHITE_100))
        ty = ty + line.h + 3 * s
    end
end

return overlay

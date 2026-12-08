  -- ---------- F10 "Campaign" per player group: questions go to the app as MENU, answers come back through the hook ----------
  local menus, picks, marks, nextMark = {}, {}, {}, 7300
  local function gidOf(un) local u = Unit.getByName(un or "") return u and u:isExist() and u:getGroup():getID() end
  local function ask(a) log("MENU", a[1], a[2], a[3] or "") end
  local function kmenu(u)
    local okg, g = pcall(function() return u:getGroup():getID() end)
    local un = raw(u)
    if not okg or not un or menus[g] then return end
    local root = missionCommands.addSubMenuForGroup(g, "Campaign")
    menus[g] = root
    missionCommands.addCommandForGroup(g, "Situation and tasking", root, ask, { un, "situation" })
    missionCommands.addCommandForGroup(g, "CAS: check in with JTAC", root, ask, { un, "jtac" })
    missionCommands.addCommandForGroup(g, "New target (pop-up)", root, ask, { un, "tasks" })
    missionCommands.addCommandForGroup(g, "Next sortie (after landing)", root, ask, { un, "next" })
  end
  local function where(x, z)                                -- coordinates as on the kneeboard: degrees/minutes, MGRS, altitude
    local h = land.getHeight({ x = x, y = z })
    local lat, lon = coord.LOtoLL({ x = x, y = h, z = z })
    local function dm(v, w, p, n) local a = math.abs(v) local d = math.floor(a) return string.format("%s %0" .. w .. "d°%06.3f'", v >= 0 and p or n, d, (a - d) * 60) end
    local s = dm(lat, 2, "N", "S") .. " " .. dm(lon, 3, "E", "W")
    local ok, m = pcall(coord.LLtoMGRS, lat, lon)
    if ok and m then s = s .. string.format(" · MGRS %s %s %05d %05d", m.UTMZone, m.MGRSDigraph, m.Easting, m.Northing) end
    return s .. string.format(" · %d ft", math.floor(h * 3.28084 + 0.5))
  end
  local function say(s)
    local g = gidOf(s.u)
    local t = s.t or ""
    if s.x then t = t:gsub("{POS}", function() return where(s.x, s.z) end) end
    if g then trigger.action.outTextForGroup(g, t, s.s or 30) else trigger.action.outTextForCoalition(D.side or 2, t, s.s or 30) end
  end
  local function mark(m)
    local g = gidOf(m.u)
    if not g then return end
    if marks[g] then trigger.action.removeMark(marks[g]) end
    nextMark = nextMark + 1
    marks[g] = nextMark
    trigger.action.markToGroup(nextMark, m.t, { x = m.x, y = land.getHeight({ x = m.x, y = m.z }), z = m.z }, g, true)
  end
  local function pickmenu(m)                                -- pick list under Campaign: one MENU unit pick key per entry
    local g = gidOf(m.u)
    if not g or not menus[g] then return end
    if picks[g] then missionCommands.removeItemForGroup(g, picks[g]) end
    picks[g] = missionCommands.addSubMenuForGroup(g, m.t, menus[g])
    for _, it in ipairs(m.items or {}) do missionCommands.addCommandForGroup(g, it.l, picks[g], ask, { m.u, "pick", it.k }) end
  end

  -- Live commands from the app through the hook (DcsFrontHook.lua): { seq, add = { entries as in DCSFRONT.spawn }, del = { keys } }. Receipt: CMD seq adds dels.
  -- Plus answers to F10: say = { { u, t, s, x, z } }, mark = { { u, t, x, z } }, smoke = { { x, z, c } }, menu = { { u, t, items = { { l, k } } } }.
  function D.cmd(c)
    for _, e in ipairs(c.add or {}) do
      if not byKey[e.k] then S[#S + 1] = e byKey[e.k] = e e.base = e.n end
    end
    for _, k in ipairs(c.del or {}) do
      local e = byKey[k]
      if e and not e.done then
        if e.live then out(e, timer.getTime()) end
        e.done = true
      end
    end
    for _, m in ipairs(c.msg or {}) do trigger.action.outTextForCoalition(D.side or 2, m, 20) end      -- news on the radio
    for _, s in ipairs(c.say or {}) do pcall(say, s) end
    for _, m in ipairs(c.mark or {}) do pcall(mark, m) end
    for _, m in ipairs(c.smoke or {}) do pcall(trigger.action.smoke, { x = m.x, y = land.getHeight({ x = m.x, y = m.z }), z = m.z }, m.c or 1) end
    for _, m in ipairs(c.menu or {}) do pcall(pickmenu, m) end
    log("CMD", c.seq, #(c.add or {}), #(c.del or {}))
  end


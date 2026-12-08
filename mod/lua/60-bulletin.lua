  -- AWACS picture every 5 min: hostile air groups within 120 NM, the nearest as bearing/range/altitude from the player
  if D.awacs then
    local foe = D.side == 1 and coalition.side.BLUE or coalition.side.RED
    timer.scheduleFunction(function(_, t)
      for _, q in ipairs(pl) do                                -- picture per player (bearing from their position)
        local n, best, bd = 0, nil, 222240
        for _, g in ipairs(coalition.getGroups(foe, Group.Category.AIRPLANE) or {}) do
          local p = lead(g)
          local d = p and math.sqrt((p.x - q.x) ^ 2 + (p.z - q.z) ^ 2)
          if d and d < 222240 then
            n = n + 1
            if d <= bd then bd, best = d, p end
          end
        end
        if n > 0 then
          local brg = math.floor((math.deg(math.atan2(best.z - q.z, best.x - q.x)) + 360) % 360 + 0.5) % 360
          local msg = string.format("%s: picture, %d group%s hostile. Nearest BRA %03d / %d NM / %d000 ft.",
            D.awacs, n, n > 1 and "s" or "", brg, math.floor(bd / 1852 + 0.5), math.floor(best.y / 304.8 + 0.5))
          if #pl > 1 and q.g then trigger.action.outTextForGroup(q.g, msg, 15) else trigger.action.outTextForCoalition(D.side, msg, 15) end
        end
      end
      return t + 300
    end, nil, timer.getTime() + 90)
  end

  -- Tick for the war clock + positions: campaign flights (groups "F<id> ...") and scheduled ground groups inside the bubble
  timer.scheduleFunction(function(_, t)
    log("T")
    for _, side in ipairs({ coalition.side.RED, coalition.side.BLUE }) do
      for _, g in ipairs(coalition.getGroups(side) or {}) do        -- aircraft and helicopters (name "F<id> ...")
        local gn = name(g)
        if gn and gn:match("^F%d+ ") then
          for _, u in ipairs(g:getUnits() or {}) do
            if u:isExist() and u:getLife() > 0 then
              local p = u:getPoint()
              log("POS", gn, f0(p.x), f0(p.z), f0(p.y))
              break
            end
          end
        end
      end
    end
    for _, e in ipairs(S) do
      local gr = e.live and e.cat > 1 and Group.getByName(e.n)
      local p = gr and gr:isExist() and lead(gr)
      if p then log("POS", e.n, f0(p.x), f0(p.z), "0") end
    end
    return t + 60
  end, nil, timer.getTime() + 5)


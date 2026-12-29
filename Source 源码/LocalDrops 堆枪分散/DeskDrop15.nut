// L4D2 Desk local drop test. Explicit opt-in, one human, listen server, LAN coop and cheats only.
// Run again to stop. No persistent bindings, console variables, inventory writes or entity removals.
local root=getroottable()
if ("DeskDrop15" in root) {
    local old=root.DeskDrop15
    if (typeof old!="table" || !("version" in old) || old.version!="desk-drop-v2") {
        printl("[Desk] Cannot change another spacing script. Start a new map.")
        return
    }
    if (old.on) {
        old.Stop()
        printl("[Desk] Local drop spacing OFF")
        return
    }
    // The first command after an automatic stop only acknowledges it. A request to
    // switch off must not become an accidental restart when the player respawns.
    if (old.autoStopped) {
        old.autoStopped=false
        printl("[Desk] Local drop spacing OFF (already stopped)")
        return
    }
}
local state={
    version="desk-drop-v2", on=false, autoStopped=false, actor=null, level="", last=null, pending=null, due=0.0,
    history=[], tick=0, observed=0, eligible=0, dense=0, moved=0, skipped=0, cursor=0, far=0.0,
    activeSince=0.0, latest=null, serial=1,
    names=["smg","smg_silenced","smg_mp5","pumpshotgun","shotgun_chrome","rifle","rifle_ak47","rifle_desert","rifle_sg552","autoshotgun","shotgun_spas","hunting_rifle","sniper_military"],
    function Stop() {
        this.on=false
        this.pending=null
        this.last=null
        this.latest=null
        this.history.clear()
    },
    function Alone() {
        local h=this.actor
        if (IsDedicatedServer() || !h || !h.IsValid() || h!=GetListenServerHost() || IsPlayerABot(h) ||
            !h.IsSurvivor() || h.GetHealth()<=0 || Time()<this.activeSince ||
            Director.GetGameModeBase()!="coop" || Director.GetMapName()!=this.level ||
            Convars.GetFloat("sv_lan")!=1 || Convars.GetFloat("sv_cheats")!=1) return false
        local p=null
        while ((p=Entities.FindByClassname(p,"player"))!=null) {
            if (p!=h && !IsPlayerABot(p)) return false
        }
        return true
    },
    function Primary(w) {
        if (!w || !w.IsValid()) return false
        local cls=w.GetClassname()
        foreach(n in this.names) if (cls=="weapon_"+n) return true
        return false
    },
    function Loose(w) {
        if (!this.Primary(w) || w.GetOwnerEntity()!=null || w.GetMoveParent()!=null) return false
        local n=w.GetName()
        return !n || n==""
    },
    function Clear(a,b) {
        local ray={start=a,end=b,mask=0x201400B,ignore=this.actor}
        TraceLine(ray)
        return ("fraction" in ray) && ray.fraction>=0.9999 && (!("startsolid" in ray) || !ray.startsolid)
    },
    function Place(f) {
        local top=f+Vector(0,0,35), bottom=f-Vector(0,0,20)
        local ray={start=top,end=bottom,mask=0x201400B,ignore=this.actor}
        TraceLine(ray)
        if (!("fraction" in ray) || ray.fraction<0.5 || ray.fraction>0.78 ||
            ("startsolid" in ray && ray.startsolid)) return null
        if (("enthit" in ray) && ray.enthit && ray.enthit.IsValid() && ray.enthit.GetClassname()!="worldspawn") return null
        local point=top-Vector(0,0,55.0*ray.fraction-10.0)
        local center=this.actor.GetOrigin()+Vector(0,0,33)
        if (!this.Clear(center,point) || !this.Clear(point,point+Vector(0,0,22))) return null
        foreach (off in [Vector(17,0,0),Vector(0,17,0),Vector(-17,0,0),Vector(0,-17,0)]) {
            local p=point+off
            if (!this.Clear(point,p)) return null
            local foot={start=p,end=p-Vector(0,0,19),mask=0x1400B,ignore=this.actor}
            TraceLine(foot)
            if (!("fraction" in foot)||foot.fraction<0.25 || foot.fraction>0.81 ||
                ("startsolid" in foot && foot.startsolid)) return null
        }
        return point
    },
    function Consider(w) {
        if (!this.Loose(w)) return
        local h=this.actor,feet=h.GetOrigin(),from=w.GetOrigin()
        if ((feet-from).Length()>128.0 || from.z<feet.z-18 || from.z>feet.z+70) return
        local p=null
        while ((p=Entities.FindByClassname(p,"player"))!=null) {
            local inv={}
            GetInvTable(p,inv)
            foreach (key,x in inv) if (x==w) return
        }
        this.eligible++
        local points=[],clean=[],neighbors=0
        foreach (x in this.history) {
            if (x==w || !this.Loose(x)) continue
            clean.append(x)
            local at=x.GetOrigin()
            if ((at-feet).Length()<240) points.append(at)
            if ((at-from).Length()<56) neighbors++
        }
        clean.append(w)
        if (clean.len()>96) clean.remove(0)
        this.history=clean
        // Leave normal swaps alone. Never move an existing pile or sweep the map.
        if (neighbors<9) return
        this.dense++
        local best=null,score=-100.0
        local phase=this.cursor
        this.cursor++
        for (local j=0;j<24;j++) {
            local k=(phase*7+j*5)%24
            local a=QAngle(0,(k%12)*30+(k>=12?15:0),0).Forward()
            local dest=feet+a.Scale(k>=12?108.0:72.0)
            if ((dest-from).Length()>126 || (dest-from).Length()<42) continue
            local candidate=100.0,near=0
            foreach (x in points) {
                local d=(x-dest).Length()
                if (d<36) near++
                if (d<candidate) candidate=d
            }
            if (near>=4) continue
            local rank=candidate-12*near
            if (rank<=score) continue
            local pos=this.Place(dest)
            if (!pos || (pos-from).Length()>128) continue
            score=rank
            best=pos
            if (score>=50) break
        }
        if (!best || !this.Loose(w)) {this.skipped++;return}
        w.SetOrigin(best)
        w.SetVelocity(Vector(0,0,0))
        local d=(w.GetOrigin()-from).Length()
        if ((w.GetOrigin()-best).Length()<=2) {
            this.moved++
            this.latest=w
            if (d>this.far) this.far=d
        } else this.skipped++
    },
    function Poll() {
        if (!this.on) return
        if (!this.Alone()) {
            this.autoStopped=true
            this.Stop()
            printl("[Desk] Local drop spacing OFF (local session changed)")
            return
        }
        this.tick++
        local t={}
        GetInvTable(this.actor,t)
        local now=("slot0" in t)?t.slot0:null
        if (!this.Primary(now)) now=null
        if (this.pending && Time()>=this.due) {
            local x=this.pending
            this.pending=null
            if (now && now==this.last && now!=x && Time()<=this.due+0.8) this.Consider(x)
        }
        if (now!=this.last) {
            this.pending=null
            if (now && this.Primary(this.last)) {
                this.pending=this.last
                this.due=Time()+0.18
                this.observed++
            }
            this.last=now
        }
        local code="if (\"DeskDrop15\" in getroottable() && ::DeskDrop15.on && ::DeskDrop15.serial=="+this.serial+") ::DeskDrop15.Poll()"
        DoEntFire("!self","RunScriptCode",code,0.20,null,this.actor)
    }
}
if (IsDedicatedServer() || !("GetInvTable" in root)) {
    printl("[Desk] Local drop spacing OFF (requires local coop)")
    return
}
state.actor=GetListenServerHost()
state.level=Director.GetMapName()
state.activeSince=Time()
if (!state.Alone()) {
    printl("[Desk] Local drop spacing OFF (requires one living human host in local coop with sv_lan 1 and sv_cheats 1)")
    return
}
if ("DeskDrop15" in root) state.serial=root.DeskDrop15.serial+1
::DeskDrop15 <- state
state.on=true
printl("[Desk] Local drop spacing ON")
state.Poll()

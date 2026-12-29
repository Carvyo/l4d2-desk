// Temporary local campaign only. No hooks, entity removal, network or permanent bindings.
if ("L4D2Desk10" in getroottable()) return
::L4D2Desk10 <- {
    token = "@ID@", mode = @MODE@, cap = @CAP@, goal = @GOAL@, map = "@MAP@",
    host = GetListenServerHost(), tick = 0, live = 0, peak = 0, front = 0,
    queue = 0, held = 0, accepted = 0, tries = 0, failed = 0, stopped = false,
    expected = 0, recent = [], points = [], cursor = 0, lastState = 0, blocked = 0,
    oldLimit = null, applied = null, current = 0, start = Time()
}
::Desk10Write <- function(state) {
    local s=::L4D2Desk10
    s.lastState=state
    local row="DESK10 "+s.token+" "+s.tick+" "+state+" "+s.live+" "+s.peak+" "+s.front+" "+s.queue+" "+s.accepted+" "+s.tries+" "+s.held+" "+s.current+" END"
    StringToFile("desk10_"+s.token+".txt",row)
    if (s.host!=null && s.host.IsValid() && (state==3 || (s.mode!=1 && s.tick%20==1) || (s.mode==1 && s.tick%32==1 && s.live+s.queue>=s.cap*0.8))) {
        local msg="L4D2 Desk  |  "+s.live+" alive  /  "+s.peak+" peak"
        if (s.mode==2) msg+="  |  "+s.accepted+" / "+s.goal
        if (state==3) msg+="  |  Done"
        ClientPrint(s.host,4,msg)
    }
}
::Desk10Stop <- function(state=10) {
    local s=::L4D2Desk10
    if (s.stopped) return
    s.stopped=true
    if (s.applied!=null && Convars.GetFloat("z_common_limit")==s.applied)
        Convars.SetValue("z_common_limit",s.oldLimit)
    ::Desk10Write(state)
}
::Desk10Local <- function() {
    local s=::L4D2Desk10, h=s.host
    if (IsDedicatedServer() || h==null || !h.IsValid() || IsPlayerABot(h) || GetListenServerHost()!=h) return false
    if (Convars.GetFloat("sv_lan")!=1 || Convars.GetFloat("sv_cheats")!=1 ||
        Director.GetMapName()!=s.map || Director.GetGameModeBase()!="coop") return false
    local person=null
    while ((person=Entities.FindByClassname(person,"player"))!=null)
        if (person!=h && !IsPlayerABot(person)) return false
    return true
}
::Desk10Areas <- function() {
    local s=::L4D2Desk10,h=s.host,p=h.GetOrigin(),a=h.EyeAngles().Forward(),areas={}
    s.points.clear()
    NavMesh.GetNavAreasInRadius(p,1650.0,areas)
    foreach(i,v in areas) {
        local c=v.GetCenter(),d=c-p,dist=d.Length()
        if (dist>300.0 && dist<1450.0 && d.z<80.0 && d.z>(-105.0) && d.Dot(a)>dist*0.73)
            s.points.append(c+Vector(0,0,5))
    }
    s.cursor=0
}
::Desk10Step <- function() {
    local s=::L4D2Desk10
    if (s.stopped) return
    s.tick++
    if (!::Desk10Local()) {::Desk10Stop(5);return}
    local h=s.host,now=Time(),p=h.GetOrigin(),a=h.EyeAngles().Forward(),z=null,n=0,front=0
    if (h.GetHealth()<=0 || !h.IsSurvivor()) {::Desk10Stop(5);return}
    while ((z=Entities.FindByClassname(z,"infected"))!=null) {
        if (z.GetHealth()<=0) continue
        n++
        local d=z.GetOrigin()-p,l=d.Length()
        if (l>1.0 && l<1800.0 && d.Dot(a)>l*0.707) front++
    }
    s.live=n
    s.front=front
    if (n>s.peak) s.peak=n
    // Keep headroom for recently killed models and asynchronous spawns.
    local lost=s.expected-n
    if (lost>0) s.recent.append({expires=now+6.0,count=lost})
    while (s.recent.len()>0 && s.recent[0].expires<=now) s.recent.remove(0)
    s.queue=0
    foreach (r in s.recent) s.queue+=r.count
    local target=s.cap
    if (s.mode==3) {
        local elapsed=now-s.start
        target=elapsed<3?0:(elapsed<10?s.cap/3:(elapsed<17?s.cap*2/3:s.cap))
        if (elapsed>=(s.cap>420?42:32)) {::Desk10Stop(3);return}
    }
    s.current=target
    local value=Convars.GetFloat("z_common_limit")
    if (value==null) {::Desk10Stop(8);return}
    if (s.oldLimit==null || value!=s.applied) s.oldLimit=value
    local limit=s.cap-s.queue
    if (limit<1) limit=1
    if (s.mode==1 && limit>s.oldLimit) limit=s.oldLimit
    if (value!=limit) {
        Convars.SetValue("z_common_limit",limit)
        if (Convars.GetFloat("z_common_limit")!=limit) {::Desk10Stop(8);return}
    }
    s.applied=limit
    if (s.mode==1) s.current=limit
    local room=target-n-s.queue
    local state=s.mode==1?4:1
    s.expected=n
    if (s.mode==2 && s.accepted>=s.goal) {::Desk10Stop(3);return}
    if (s.mode==2 && (now-s.start>1200 || s.tick>4800)) {::Desk10Stop(7);return}
    if (room<=0 || h.IsIncapacitated()) {
        if (s.mode!=1) state=2
        s.held++
    }
    else if (s.mode!=1) {
        if (s.points.len()==0 || (s.mode==2 && s.tick%20==1)) ::Desk10Areas()
        if (s.points.len()==0) {
            state=6
            s.blocked++
            if (s.blocked>=40) {::Desk10Stop(9);return}
        }
        else {
            s.blocked=0
            // The manager only installs a dense trial after it confirms the expanded client.
            local burst=s.cap>420?24:(s.mode==3?12:8)
            for (local i=0;i<burst && i<room && (s.mode==3 || s.accepted<s.goal);i++) {
                local spot=s.points[s.cursor%s.points.len()]
                s.cursor+=(s.points.len()%23==0?1:23)
                s.tries++
                if (ZSpawn({type=0,pos=spot})) {s.accepted++;s.expected++;s.failed=0}
                else {s.failed++;if (s.failed>=48) {::Desk10Stop(7);return}}
            }
        }
    }
    if (s.tick%4==1 || state!=s.lastState) ::Desk10Write(state)
    DoEntFire("!self","RunScriptCode","::Desk10Step()",0.25,null,h)
}
::Desk10Step()

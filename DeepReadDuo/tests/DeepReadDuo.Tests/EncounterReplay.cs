using System.Text.Json;
using DeepReadDuo.Core;

internal static class EncounterReplay
{
    // 老采集没有助手朝向、隐藏物体和图标。只回放能重建的行，不从按键或提示文本伪造事件。
    public static void Run(string root,Action<bool,string> check)
    {
        var rows=new List<ObservationLogRecord>();
        foreach(var path in Directory.EnumerateFiles(root,"observations*.jsonl"))
        foreach(var line in File.ReadLines(path))
        {
            if (!line.Contains("\"local-observation\"")) continue;
            var r=JsonSerializer.Deserialize<ObservationLogRecord>(line)!;
            rows.Add(r);
        }
        rows.Sort((a,b)=>a.Frame.CompareTo(b.Frame));
        foreach(bool local in new[]{true,false})
        {
            var path=new List<Room>();
            foreach(var row in rows)
            {
                var a=row.Players.FirstOrDefault(p=>p.Local==local && p.Visible);
                if(a==null || Expedition.Locate(new(a.X,a.Z)) is not {} room || path.LastOrDefault()==room.Id) continue;
                path.Add(room.Id);
            }
            Console.WriteLine($"REPLAY path={string.Join(",",path)}");
            check(path.SequenceEqual(new[]{Room.Start,Room.Pari,Room.Sword,Room.Sea,Room.Vault}),"回放两人转场顺序");
        }
        rows.RemoveAll(r=>r.BossKey==null);
        check(rows.Count>0,"回放有首领快照");
        var plans=new[]{new ArenaPlan(),new ArenaPlan()};
        int ready=0,heal=0,core=0;
        int decisions=0, invalid=0, count=0;
        var codes=new HashSet<string>();
        foreach(var r in rows)
        {
            if(r.Players.Count!=2 || r.Players.Count(p=>p.Local)!=1 ||
                r.TargetX is not float x || r.TargetZ is not float z || r.TargetAlive!=true ||
                !Enum.TryParse<DuoSlot>(r.LocalSlot,out var original))
            { foreach(var solver in plans)solver.Reset(); continue; }
            var boss=BossCatalog.All.Single(b=>b.Key.ToString()==r.BossKey);
            var pos=new Planar(x,z);
            var roster=r.Players.OrderByDescending(p=>p.Local).ToArray();
            var edges=new List<TetherSample>();
            ulong Id(string role)=>role switch {"Local"=>11,"Partner"=>22,"Boss"=>33,_=>99};
            foreach(var edge in r.TetherEdges??[])
            {
                var parts=edge.Split(':');
                var ends=parts[1].Split("->");
                edges.Add(new(ushort.Parse(parts[0]),0,Id(ends[0]),Id(ends[1])));
            }
            TetherScan? Read(ulong actor)=>r.TetherEdges==null ? null : TetherScan.Ok(edges.Where(e=>e.SourceGameObjectId==actor).ToArray());
            var cast=r.TargetCasting==true ? r.TargetCastId??0 : 0;
            var target=Id(r.TargetCastTargetRole switch {"local"=>"Local","partner"=>"Partner",_=>""});
            var scene=new ArenaFrame(cast==0?[]:[new(33,33,boss.Oid,pos,0,cast,pos,target)],[]);

            for(int i=0;i<2;i++)
            {
                var slot=i==0?original:original.Other();
                ObservedPlayer Player(int j)
                {
                    var p=roster[j];
                    ulong id=j==0?11u:22u;
                    return new(id,id,id,i==j,p.Alive,p.Visible,new(p.X,p.Z),p.Hp,p.MaxHp,p.CastId,p.Casting,p.Statuses,Read(id));
                }
                var me=Player(i);var partner=Player(1-i);
                var snap=new ObservationSnapshot(r.Generation,r.Frame,r.AtMsFromStart,r.ModuleActive,r.ModuleType,r.IpcError,
                    new(33,33,boss.Oid,boss.Oid,true,r.TargetTargetable==true,pos,cast,cast!=0,1,1,Read(33),target),
                    r.TargetReadError??"",new(true,boss,""),new(r.PartyValid,r.PartyReady,slot,slot.Other(),
                    new(partner.ContentId,partner.GameObjectId,false,partner.IsAlive,partner.IsVisible),""),
                    [me,partner],r.ReadError,DaryaCastObservation.Ok(r.Spread45811Count??0,r.Unexpected47089Count??0));
                if (DuoBattle.Ready(snap,snap.CollectedAtMs,false))
                {
                    ready++;
                    var patient=DuoBattle.Patient(me,partner);
                    if (patient!=null) heal++;
                    if(i==0 && r.CoreProbeAction is >0 && Enum.TryParse<CoreCandidateTarget>(r.CoreProbeTargetRole,out var kind)
                        && DuoBattle.Allowed(r.CoreProbeAction.Value,kind,kind==CoreCandidateTarget.LocalPlayer?11ul:33ul,33,11)) core++;
                }
                var route=new ArenaRoute(boss,scene,me.Position){AdditionalClear=plans[i].FieldClear};
                var result=plans[i].Evaluate(snap,scene,new(true,true,true),route.Safe,route.Immediate);
                if(result.Code!="") codes.Add(result.Code);
                count++;
                if (result.Goal is not {} goal) continue;
                decisions++;
                if(!route.Safe(goal) || !r.PartyReady || !me.IsAlive || !partner.IsAlive ||
                    result.Code=="A4" && edges.Any(e=>e.Id==377) ||
                    result.Code=="A4" && me.Position.DistanceTo(partner.Position)>=goal.DistanceTo(partner.Position)) invalid++;
            }
        }
        Console.WriteLine($"REPLAY eligible={ready} healSnapshots={heal} candidateSnapshots={core}");
        Console.WriteLine($"REPLAY bossRows={rows.Count} perspectives={count} goals={decisions} invalid={invalid} recognized={string.Join(',',codes.Order())}");
        check(count>0 && decisions>0 && invalid==0,"三首领历史快照双视角：场界、队伍、水线约束");
    }
}

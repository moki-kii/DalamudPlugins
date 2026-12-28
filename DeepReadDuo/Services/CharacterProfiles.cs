using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using DeepReadDuo.Core;

namespace DeepReadDuo.Services;

// One directory per stable player identity. No cross-process read/modify/write of a shared profile list.
internal sealed class CharacterProfiles<T>(string root,DuoConfig legacy) where T:DuoConfig,new()
{
    private ulong bound;
    private string path="";
    public T Settings {get;private set;}=new();
    public RepairLog? RepairDiagnostics {get;private set;}
    public LocalObservationLog? Log {get;private set;}
    public string Label {get;private set;}="";
    public string Error {get;private set;}="";
    public bool Matches(ulong id)=>id!=0 && id==bound && Log!=null;
    public static string Key(ulong id)
    {
        if(id==0) throw new ArgumentOutOfRangeException(nameof(id));
        Span<byte> bytes=stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes,id);
        return Convert.ToHexString(SHA256.HashData(bytes))[..32];
    }

    public void Switch(ulong id,Action stop)
    {
        if(bound==id) return;
        // Stop closes the old capture using the old writer before installing the new one.
        if(Log!=null) stop();
        bound=id; RepairDiagnostics=null; Log=null; Settings=new(); Label=Error=path="";
        if(id==0) return;
        try
        {
            var key=Key(id);
            var dir=Path.Combine(root,"characters",key);
            path=Path.Combine(dir,"settings.json");
            Directory.CreateDirectory(dir);
            T cfg;
            try
            {
                cfg=JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? throw new JsonException();
                if(cfg.Version>DuoConfig.CurrentVersion) throw new InvalidDataException();
                cfg.Migrate();
            }
            catch(FileNotFoundException)
            {
                // A shared pre-0.40 slot or pass choice has no reliable owner.
                cfg=new T {
                    EnableHints=legacy.EnableHints,EnableCombatHud=legacy.EnableCombatHud,
                    DrawLocalArena=legacy.DrawLocalArena
                };
            }
            cfg.Sanitize();
            Settings=cfg;
            Label=key[..8];
            RepairDiagnostics=new RepairLog(dir);
            Log=new LocalObservationLog(dir,8L*1024*1024);
        }
        catch(Exception ex) { Error="角色配置读取失败，已暂停。请检查配置后重载插件（"+ex.GetType().Name+"）"; }
    }

    public bool Save(ulong current)
    {
        if(!Matches(current)) return false;
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Settings.Sanitize();
            File.WriteAllText(temp,JsonSerializer.Serialize(Settings));
            File.Move(temp,path,true);
            Error="";
            return true;
        }
        catch(Exception ex)
        {
            Error="本次设置只在当前会话生效，保存失败（"+ex.GetType().Name+"）";
            return false;
        }
        finally { try { File.Delete(temp); } catch(IOException) { } catch(UnauthorizedAccessException) { } }
    }
}
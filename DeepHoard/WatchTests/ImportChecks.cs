using DeepDungeon.Fsd.Runtime;
using System.Text.Json;

namespace DeepHoard;

internal static class ImportChecks
{
    public static void Run(string[] args)
    {
        var directory = Directory.CreateTempSubdirectory("DeepHoardTest-");
        string legacy = Path.Combine(directory.FullName, "NewFolder3.json");
        string backup = Path.Combine(directory.FullName, "BeforeImport.json");
        try
        {
            const string sample = """
                {"$type":"NewFolder3.Configuration, NewFolder3",
                 "Fsd":{"Farming":{"DungeonId":2,"Preferences":{"$type":"dictionary",
                 "Hoard:Create":{"$type":"old","Cycles":7,"OpenGold":true}}},
                 "RecoveryPotionHpThresholdPercent":75,"UseDetailedMap":true},
                 "MovementYSubtract":-7,"AutoYAxisAdjustment":true,"CommunityEvidenceInstallationToken":"private"}
                """;
            File.WriteAllText(legacy,sample);
            var live = new FsdSettings();
            var current = new ImportSettings(live,0,false,false,true,true,true);
            int saves=0;
            void Apply(ImportSettings item) => item.CopyTo(live);
            void Save() => saves++;
            ImportSettings.Transfer(legacy,backup,current,Apply,Save,false);
            if(live.Farming.DungeonId!=2 || live.Farming.Preferences["Hoard:Create"].Cycles!=7 ||
                !live.Farming.Preferences["Hoard:Create"].OpenGold || live.UseDetailedMap ||
                live.RecoveryPotionHpThresholdPercent!=75 || saves!=1 || File.ReadAllText(legacy)!=sample ||
                File.ReadAllText(backup).Contains("private")) throw new Exception("import");
            var read=ImportSettings.Read(legacy);
            if(read.RecoverRotation!=null || read.MovementYSubtract!=-7 || !read.AutoYAxisAdjustment)
                throw new Exception("optional fields");
            Console.WriteLine("OK legacy import and source integrity");
            ImportSettings.Transfer(backup,backup,current,Apply,Save,true);
            if(live.Farming.DungeonId!=4 || live.RecoveryPotionHpThresholdPercent!=90 || saves!=2 ||
                ImportSettings.Read(backup).RestartRsrInAuto!=true) throw new Exception("restore");
            Console.WriteLine("OK restore");
            try {
                ImportSettings.Transfer(legacy,backup,current,Apply,()=>throw new IOException(),false);
                throw new Exception("save should fail");
            } catch(IOException) { }
            if(live.Farming.DungeonId!=4) throw new Exception("rollback");
            Console.WriteLine("OK rollback");
            var before=File.ReadAllText(backup);
            foreach(var invalid in new[]{"{","{}",sample.Replace("75","110"),sample.Replace("-7","-88"),sample.Replace(":7,",":0,")})
            {
                File.WriteAllText(legacy,invalid);
                try {
                    ImportSettings.Transfer(legacy,backup,current,Apply,Save,false);
                    throw new Exception("accepted invalid settings");
                } catch(Exception e) when(e is JsonException or InvalidDataException or InvalidOperationException) { }
                if(saves!=2 || live.Farming.DungeonId!=4 || File.ReadAllText(backup)!=before)
                    throw new Exception("invalid settings mutated state");
            }
            Console.WriteLine("OK invalid import preserves current settings and backup");
            if(args.Length==1)
            {
                var actual=ImportSettings.Read(args[0]);
                actual.CopyTo(live);
                FsdSettingsValidator.ValidateOrThrow(live);
                Console.WriteLine("OK local configuration read-only");
            }
        }
        finally
        {
            File.Delete(legacy);
            File.Delete(backup);
            directory.Delete();
        }
    }
}


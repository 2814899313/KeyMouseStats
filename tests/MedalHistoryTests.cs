using System;
using System.IO;
using KeyMouseStats;

internal static class MedalHistoryTests
{
    private static int _checks;
    private static void Check(bool value,string label){if(!value)throw new Exception(label);_checks++;}
    private static void Main(){Environment.ExitCode=KeyMouseStats.Tests.TestDiagnostics.Run("MedalHistoryTests",Run);}
    private static void Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"MedalHistoryTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        Store.DataDirectory=Path.Combine(dir,"text-stats");NativeBoot.RootOverride=dir;
        try
        {
            Check(NativeBoot.TryEnsure(),"sandbox native engine available");string path=MedalFlowHistoryReader.CurrentPath;
            Check(path==Path.Combine(dir,KmsSchema.DbFileName)&&path!=Path.Combine(Store.DataDirectory,KmsSchema.DbFileName),"medals use the actual event-database root, independently of legacy text storage");
            using(KmsDb db=KmsDb.OpenWriter(path))
            {
                KmsSchema.Ensure(db);DateTime oldDay=new DateTime(2020,1,2),recentDay=new DateTime(2025,12,31);
                Session(db,oldDay.AddHours(9),oldDay.AddHours(10),5000);
                Session(db,recentDay.AddHours(23).AddMinutes(54),recentDay.AddHours(23).AddMinutes(56),20);
                // Burst end is a flush boundary, not necessarily an input timestamp.
                Burst(db,recentDay.AddHours(23).AddMinutes(54),recentDay.AddHours(23).AddMinutes(56));
                MedalFlowHistoryReader reader=new MedalFlowHistoryReader();
                long before=db.ScalarLong("SELECT total_changes();",null);
                MedalFlowHistory history=reader.Read(path,null);
                Check(history.Available&&history.Deep.Count>=1,"whole history includes old database-only days");
                Check(history.Deep[0].Start.Date==oldDay,"no today or rolling-window cutoff");
                Check(!history.NewYearInput.HasValue,"flush end and overlapping activity do not prove New Year input");
                MedalHallSnapshot snapshot=MedalEvaluationService.Evaluate(null,null,history,recentDay);
                Check(snapshot.Entries[10].Tier==MedalTier.Bronze&&snapshot.Entries[10].Dates[0]==oldDay,"existing flow analyzer supplies first deep award");
                Burst(db,recentDay.AddHours(23).AddMinutes(55),recentDay.AddHours(23).AddMinutes(56));
                history=reader.Read(path,null);
                Check(history.NewYearInput==recentDay.AddHours(23).AddMinutes(55),"cache notices newly appended precise evidence");
                long afterWrites=db.ScalarLong("SELECT total_changes();",null);reader.Read(path,null);
                Check(db.ScalarLong("SELECT total_changes();",null)==afterWrites&&afterWrites==before+1,"settlement never writes tags or counters");
                Check(db.ScalarLong("SELECT COUNT(*) FROM events_window_session WHERE semantic_tag<>'';",null)==0,"no semantic-tag side effects");
                bool cancelled=false;try{reader.Read(path,delegate{return true;});}catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,"history calculation supports cancellation");
                db.Execute("DELETE FROM events_input_burst;");history=reader.Read(path,null);
                Check(!history.NewYearInput.HasValue,"deleted input evidence is not retained by cache");
            }
            Check(!new MedalFlowHistoryReader().Read(Path.Combine(dir,"missing.db"),null).Available,"missing database remains absent");
            Check(!File.Exists(Path.Combine(dir,"missing.db")),"read path never creates missing databases");
        }
        finally
        {
            NativeBoot.ReleaseForTest();
            // CLR P/Invoke retains its own reference to the loaded DLL until process exit.
            try{Directory.Delete(dir,true);}catch(UnauthorizedAccessException){}catch(IOException){}
        }
        Console.WriteLine("MedalHistoryTests: "+_checks+" assertions passed");
    }
    private static void Session(KmsDb db,DateTime start,DateTime end,long keys)
    {
        db.Execute("INSERT INTO events_window_session(start_ts_ms,end_ts_ms,day,process_path,process_name,key_count,active_ms,category_id) VALUES(?,?,?,?,?,?,?,0);",
            new object[]{Ms(start),Ms(end),start.ToString("yyyy-MM-dd"),"editor.exe","editor.exe",keys,(long)(end-start).TotalMilliseconds});
    }
    private static void Burst(KmsDb db,DateTime start,DateTime end)
    {
        db.Execute("INSERT INTO events_input_burst(start_ts_ms,end_ts_ms,day,key_count,iki_avg_ms,iki_var,category_id) VALUES(?,?,?,10,150,500,0);",
            new object[]{Ms(start),Ms(end),start.ToString("yyyy-MM-dd")});
    }
    private static long Ms(DateTime at){return (long)(at.ToUniversalTime()-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds;}
}

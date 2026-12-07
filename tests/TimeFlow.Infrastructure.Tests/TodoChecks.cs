using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TimeFlow.Infrastructure.Persistence;
internal static class TodoChecks
{
    internal static void Run(string root, Action<bool,string> check)
    {
        var path = Path.Combine(root,"todos.db");
        using(var old = new TimeFlowDbContext(path))
        {
            old.GetService<IMigrator>().Migrate("20261119000200_AddSettings");
            old.Database.ExecuteSqlRaw("INSERT INTO AppSettings(Key,Value) VALUES ('SaveTitles','false');");
            old.Database.ExecuteSqlRaw("INSERT INTO Applications(Identity,DisplayName,Category) VALUES ('prior','Prior',4);");
        }
        var tracking = new TrackingStore(path); tracking.Initialize(); tracking.Initialize();
        check(!tracking.ReadSaveTitles() && tracking.ReadAll().Applications.Single().Identity == "prior", "todo migration preserves existing settings and application data");
        var store = new TodoStore(path); store.Save("a", "  First task  ", false); store.Save("b", "Second task", false);
        check(new TodoStore(path).Read().Single(x=>x.Id=="a").Title=="First task", "todo survives reopening with trimmed title");
        store.Save("a","Renamed ' task",true);
        var rows=store.Read(); check(rows.Count==2 && rows[0].Id=="b" && rows[1].Completed && rows[1].Title=="Renamed ' task", "todo rename completion and unfinished ordering persist");
        store.Save("a","Renamed ' task",false);
        check(!store.Read().Single(x=>x.Id=="a").Completed,"todo completion can be undone");
        bool rejected=false;try{store.Save("a","  ",false);}catch(ArgumentException){rejected=true;}
        check(rejected && store.Read().Single(x=>x.Id=="a").Title=="Renamed ' task","invalid empty edit preserves saved task");
        rejected=false;try{store.Save("c",new string('x',201),false);}catch(ArgumentException){rejected=true;}
        check(rejected && store.Read().Count==2,"overlong task is rejected without insertion");
        store.Delete("a"); check(new TodoStore(path).Read().Single().Id=="b","todo delete affects only selected task and persists");
    }
}

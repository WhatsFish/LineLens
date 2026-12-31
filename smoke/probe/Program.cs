using System.Windows;
using System.IO;
using System.Reflection;
using LineLens;
class Program:IDisposable
{
    public void Dispose(){}
    static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    [STAThread]
    static int Main(string[] args)
    {
        using var log=new StreamWriter(args[1]){AutoFlush=true};
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async (_,_)=>{
            try{
                var info=typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
                log.WriteLine(info);
                foreach(bool allowed in new[]{true,false}){
                    string folder=Path.Combine(args[0],allowed?"LineLens":"Denied");
                    var store=new SettingsStore(Path.Combine(folder,"model.dat"));
                    const string address="https://example.invalid/v1";
                    const string model="isolated-090";
                    string key="fixture-"+(allowed?"yes":"no");
                    var study=new VideoChord(1,allowed?'3':'9');
                    var follow=new VideoChord(7,'8');
#if OLD
                    Check(info.StartsWith("0.8.5-preview+abf3765"),"old version");
                    store.Save(new ModelSettings{Provider=Provider.Custom,Address=address,Chat=true,Key=key,Model=model,AllowText=allowed});
                    new ExtractionPreference(folder).Choose(!allowed);
                    var book=new Notebook(Path.Combine(folder,"Notebook.sqlite"));
                    await book.InitializeAsync();
                    if(!book.Entries.Any())await book.SaveAsync(NotebookEntry.Create(new("词汇","audit","审计"),"They love a good audit."));
#else
                    Check(info=="0.9.0-preview+2727e56f1320d92ff769e7a326a565c9128dc3ec","new version");
                    var saved=store.Read();
                    Check(saved.Profiles.Length==1 && saved.Active==saved.Profiles[0] && !saved.LocalOnly,"selected connection");
#endif
                    var profile=store.Load();
                    Check(profile.Provider==Provider.Custom && profile.Model==model && profile.Chat && profile.Address==address && profile.Key==key && profile.AllowText==allowed,"credential or grant");
                    var main=new MainWindow(store,()=>null,"http://127.0.0.1:1/v1",availableWindows:()=>[],dataFolder:folder,register:(_,_)=>new Program()){ShowActivated=false,ShowInTaskbar=false};
#if !OLD
                    main.StartOnboarding();
#endif
                    main.Show();
                    await main.Book.InitializeAsync();
                    Check(main.Book.Entries.Single() is {Expression:"audit",Meaning:"审计",Sentence:"They love a good audit."},"SQLite");
                    Check(main.Follow.Extraction.Enabled==!allowed && main.Follow.Extraction.Error==null,"preference");
#if OLD
                    main.Bindings.Change(true,study);
                    main.Bindings.Change(false,follow);
#else
                    Check(main.Tour==null,"unexpected onboarding");
                    Check(main.Bindings.Mask==(allowed?VideoChord.AlternateMask:VideoChord.Mask),"mask conflicts");
                    using var settings=new SettingsPage(store,profile);
                    Check(settings.Build.Text.Contains("0.9.0-preview") && settings.Build.Text.Contains("2727e56f13"),"build label");
                    log.WriteLine(settings.Build.Text+" mask="+main.Bindings.Mask);
#endif
                    Check(main.Bindings.Study==study && main.Bindings.Follow==follow,"shortcuts");
                    log.WriteLine($"PASS model, key, SQLite, consent={allowed}, extraction={!allowed}, {study}, {follow}");
                    main.Close();
                }
                app.Shutdown(0);
            }catch(Exception ex){log.WriteLine(ex);app.Shutdown(1);}
        };
        return app.Run();
    }
}

using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace BimTd.Revit
{
    // Schedule only for this open document. Re-read model state on the Revit thread.
    internal sealed class TDSheetSchedule
    {
        static readonly List<TDSheetSchedule> active = new List<TDSheetSchedule>();
        readonly UIApplication app;
        readonly Document document;
        readonly TDProfile settings;
        DateTime next;
        readonly int interval;
        bool busy;

        TDSheetSchedule(UIApplication ui,TDProfile profile,DateTime first,int minutes)
        {
            app=ui;
            document=app.ActiveUIDocument.Document;
            settings=profile;
            next=first;
            interval=minutes;
            app.Idling+=Tick;
            active.Add(this);
        }

        internal static void Connect(UIApplication ui,TDData data)
        {
            var doc=ui.ActiveUIDocument.Document;
            data.Schedule=delegate(TDProfile profile, DateTime first,int minutes)
            {
                var existing=active.FirstOrDefault(s=>s.document.Equals(doc));
                if (existing!=null) existing.Remove();
                if (profile!=null) new TDSheetSchedule(ui,profile,first,minutes);
            };
            data.Due=delegate
            {
                var entry=active.FirstOrDefault(s=>s.document.Equals(doc));
                return entry==null ? "" : "Next export " + entry.next.ToString("g");
            };
        }
        void Remove()
        {
            app.Idling-=Tick;
            active.Remove(this);
        }
        internal static void Stop()
        {
            foreach (var task in active.ToArray()) task.Remove();
        }
        // Idling can return a different managed wrapper for the same Revit document.
        void Tick(object sender, IdlingEventArgs args)
        {
            if (busy) return;
            if (!document.IsValidObject) { Remove(); return; }
            if (DateTime.Now<next || app.ActiveUIDocument==null || !document.Equals(app.ActiveUIDocument.Document) ||
                document.IsModifiable || document.IsReadOnly) return;
            busy=true;
            var lines=new List<string> { DateTime.Now.ToString("s") };
            try
            {
                var service=new TDSheetExport(app.ActiveUIDocument);
                service.Data.EnsureSelection(settings.Selection);
                var selected=new HashSet<string>(settings.Selection.Where(TDData.IsHostId));
                int skipped=settings.Selection.Count(id=>!TDData.IsHostId(id));
                if (skipped>0) lines.Add("Skipped linked sheets and views: "+skipped);
                var rows=service.Data.Rows.Where(r=>selected.Contains(r.Id)).ToDictionary(r=>r.Id);
                foreach (var r in rows.Values) r.Included=true;
                for (int i=0;i<settings.Overrides.Length;i+=2)
                    if (rows.ContainsKey(settings.Overrides[i])) rows[settings.Overrides[i]].Override=settings.Overrides[i+1];
                foreach (var missing in selected.Except(rows.Keys)) lines.Add("Unavailable - "+missing);
                var jobs=TDPlan.Create(settings.Selection.Where(rows.ContainsKey).Select(k=>rows[k]),settings);
                foreach (var job in jobs)
                {
                    try { if (job.Status=="Ready") { service.Run(job,settings); if (job.Status=="Ready") job.Report("Created"); } }
                    catch (Exception e) { job.Report("Failed - "+e.Message); }
                    lines.Add(job.Target+"   "+job.Status);
                }
                TDReport.Auto(jobs,settings);
            }
            catch (Exception e) { lines.Add("Failed - "+e.Message); }
            finally
            {
                try { File.AppendAllLines(Path.Combine(settings.Folder,"TDSheet-schedule.log"),lines); }
                catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
                if (interval==0) Remove();
                else next=TDPlan.NextRun(next,DateTime.Now,interval,settings.Weekdays);
                busy=false;
            }
        }
    }
}

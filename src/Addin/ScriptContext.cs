using System;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BimTd.Core;
namespace BimTd.Revit
{
    public sealed class ScriptContext
    {
        public UIApplication UIApp { get; private set; }
        public UIDocument UIDoc { get; private set; }
        public Document Doc { get; private set; }
        public IDictionary<string, object> Data { get; private set; }
        public string DataJson { get; private set; }
        readonly Func<bool> isCurrent;
        internal ScriptContext(UIApplication app, string dataJson, Func<bool> isCurrent)
        {
            UIApp = app; UIDoc = app.ActiveUIDocument; Doc = UIDoc == null ? null : UIDoc.Document; this.isCurrent = isCurrent;
            DataJson = String.IsNullOrEmpty(dataJson) ? "{}" : dataJson;
            Data = RuntimeJson.Parse(DataJson) as IDictionary<string, object>;
            if (Data == null) throw new ArgumentException("Script data phải là JSON object.");
        }
        public void CheckCancellation() { if (!isCurrent()) throw new OperationCanceledException("Yêu cầu script đã hủy hoặc hết hạn."); }
        public T ReadData<T>() { return JsonCodec.Read<T>(DataJson); }
        public Document RequireDocument() { if (Doc == null) throw new InvalidOperationException("Chưa có tài liệu Revit đang mở."); return Doc; }
        public static double Mm(double value) { return UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters); }
        public static string Id(ElementId value) { return RevitDispatcher.Id(value).ToString(CultureInfo.InvariantCulture); }
        public static ElementId ToElementId(object value)
        {
            long id = Int64.Parse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
#if REVIT2022 || REVIT2023
            return new ElementId(checked((int)id));
#else
            return new ElementId(id);
#endif
        }
    }
}

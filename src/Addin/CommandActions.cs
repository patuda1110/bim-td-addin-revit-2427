using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.UI;
using BimTd.Core;
namespace BimTd.Revit
{
    internal static class CommandActions
    {
        internal static BridgeResponse Execute(UIApplication app, BridgeRequest request, BridgeData data)
        {
            if (request.operation == "post_command") return Post(app, request, data);
            if (request.offset < 0 || request.limit < 1 || request.limit > 200 || (request.query ?? "").Length > 200) return BridgeResponse.Failure(request.id, "ARGUMENT", "offset/limit/query không hợp lệ.");
            if (request.operation == "commands")
            {
                var names = Enum.GetNames(typeof(PostableCommand)).Where(n => Matches(n, request.query)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
                data.total = names.Length;
                data.commands = names.Skip(request.offset).Take(request.limit).Select(n => Describe(app, n)).ToArray();
                Page(data, request, data.commands.Length);
                data.message = "Danh mục PostableCommand của phiên bản Revit đang chạy. available chỉ đúng lúc kiểm tra; lệnh có thể cần tương tác UI.";
                return BridgeResponse.Success(request.id, data);
            }
            Type manager = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Autodesk.Windows.ComponentManager", false)).FirstOrDefault(t => t != null);
            if (manager == null) return BridgeResponse.Failure(request.id, "RIBBON_UNAVAILABLE", "Không đọc được metadata AdWindows trong phiên Revit này. Dùng commands và API search; không gọi API nội bộ thay thế.");
            object ribbon = manager.GetProperty("Ribbon", BindingFlags.Public | BindingFlags.Static).GetValue(null, null);
            var records = new List<RibbonInfo>(); var visited = new HashSet<object>(); int budget = 20000;
            foreach (var tab in Items(Read(ribbon, "Tabs")))
            {
                string tabName = Text(tab, "Title");
                foreach (var panel in Items(Read(tab, "Panels")))
                {
                    var source = Read(panel, "Source"); string panelName = Text(source, "Title");
                    Walk(Read(source, "Items"), tabName, panelName, 0, records, visited, ref budget);
                }
            }
            var filtered = records.Where(r => Matches(r.tab + " " + r.panel + " " + r.name + " " + r.id, request.query)).ToArray();
            data.total = filtered.Length; data.ribbon = filtered.Skip(request.offset).Take(request.limit).ToArray(); Page(data, request, data.ribbon.Length);
            data.message = budget <= 0 ? "Đã chạm giới hạn khảo sát ribbon; danh mục có thể chưa đầy đủ." : "Metadata ribbon thực tế, chỉ đọc thuộc tính công khai. ID/nhãn không bảo đảm có thể PostCommand; kiểm tra bằng post_command execute=false.";
            return BridgeResponse.Success(request.id, data);
        }
        static CommandInfo Describe(UIApplication app, string name)
        {
            try
            {
                var id = RevitCommandId.LookupPostableCommandId((PostableCommand)Enum.Parse(typeof(PostableCommand), name));
                bool available = id != null && app.CanPostCommand(id);
                return new CommandInfo { name = name, commandId = id == null ? null : id.Name, available = available, availability = available ? "available-now" : "unavailable-in-current-context" };
            }
            catch (Exception) { return new CommandInfo { name = name, available = false, availability = "not-resolved-in-this-host" }; }
        }
        static BridgeResponse Post(UIApplication app, BridgeRequest request, BridgeData data)
        {
            if (String.IsNullOrWhiteSpace(request.command) || request.command.Length > 512) return BridgeResponse.Failure(request.id, "ARGUMENT", "Cần command từ danh mục Revit.");
            RevitCommandId id;
            try
            {
                string enumName = Enum.GetNames(typeof(PostableCommand)).FirstOrDefault(n => String.Equals(n, request.command, StringComparison.OrdinalIgnoreCase));
                id = enumName == null ? RevitCommandId.LookupCommandId(request.command) : RevitCommandId.LookupPostableCommandId((PostableCommand)Enum.Parse(typeof(PostableCommand), enumName));
            }
            catch (Exception) { return BridgeResponse.Failure(request.id, "COMMAND", "Không tìm thấy command ID công khai này trong host."); }
            bool available;
            try { available = id != null && app.CanPostCommand(id); }
            catch (Exception) { available = false; }
            data.available = available;
            if (request.execute != true) { data.message = available ? "Có thể gửi lệnh ở trạng thái hiện tại; chưa gửi." : "Revit không cho gửi lệnh ở trạng thái hiện tại; chưa gửi."; return BridgeResponse.Success(request.id, data); }
            if (request.documentKey != data.documentKey) return BridgeResponse.Failure(request.id, "DOCUMENT_CHANGED", "Cần documentKey đúng trước khi gửi lệnh ribbon (no-document nếu chưa mở tài liệu).");
            if (!available) return BridgeResponse.Failure(request.id, "COMMAND_UNAVAILABLE", "Lệnh không được CanPostCommand cho phép; chưa gửi.");
            if (!request.IsValidNow) return BridgeResponse.Failure(request.id, "EXPIRED", "Yêu cầu đã hủy/hết hạn; chưa gửi lệnh.");
            try { app.PostCommand(id); }
            catch (Exception) { return BridgeResponse.Failure(request.id, "COMMAND_REJECTED", "Revit từ chối PostCommand; không xác nhận đã gửi."); }
            data.posted = true; data.effectOccurred = true;
            data.message = "posted: đã đưa lệnh vào hàng đợi Revit. Chưa xác nhận hoàn tất; có thể mở hộp thoại hoặc cần bạn chọn đối tượng/điểm. Không tự gửi lặp lại.";
            return BridgeResponse.Success(request.id, data);
        }
        static void Page(BridgeData data, BridgeRequest request, int count)
        { data.truncated = (long)request.offset + count < data.total; if (data.truncated) data.nextOffset = request.offset + count; }
        static bool Matches(string text, string query) { return String.IsNullOrEmpty(query) || (text ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0; }
        static object Read(object item, string name)
        { try { if (item == null) return null; var p = item.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance); return p == null || p.GetIndexParameters().Length != 0 ? null : p.GetValue(item, null); } catch (Exception) { return null; } }
        static string Text(object item, string name) { var value = Read(item, name); return value == null ? null : value.ToString(); }
        static IEnumerable<object> Items(object collection)
        { var sequence = collection as IEnumerable; return sequence == null || collection is string ? Enumerable.Empty<object>() : sequence.Cast<object>(); }
        static void Walk(object collection, string tab, string panel, int depth, List<RibbonInfo> records, HashSet<object> visited, ref int budget)
        {
            if (depth > 8 || budget <= 0) return;
            foreach (var item in Items(collection))
            {
                if (--budget <= 0) return;
                if (item == null || !visited.Add(item)) continue;
                string id = Text(item, "Id"), name = Text(item, "Text") ?? Text(item, "AutomationName") ?? Text(item, "Name");
                if (!String.IsNullOrWhiteSpace(id) || !String.IsNullOrWhiteSpace(name)) records.Add(new RibbonInfo { tab = tab, panel = panel, id = id, name = name, kind = item.GetType().Name,
                    enabled = Read(item, "IsEnabled") as bool?, visible = Read(item, "IsVisible") as bool? });
                Walk(Read(item, "Items"), tab, panel, depth + 1, records, visited, ref budget);
                Walk(Read(item, "MenuItems"), tab, panel, depth + 1, records, visited, ref budget);
            }
        }
    }
}

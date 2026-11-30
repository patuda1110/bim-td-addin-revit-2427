using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
namespace BimTd.Core
{
    public static class RenameRules
    {
        public static void Validate(RenameChange[] changes)
        {
            if (changes == null || changes.Length < 1 || changes.Length > 2000) throw new ArgumentException("Danh sách đổi tên phải từ 1 đến 2000 view.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in changes)
            {
                long id;
                if (c == null || c.viewId == null || !Regex.IsMatch(c.viewId, "^[0-9]+$") || !Int64.TryParse(c.viewId, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id < 1 || !ids.Add(id.ToString(CultureInfo.InvariantCulture)))
                    throw new ArgumentException("ID view không hợp lệ hoặc bị lặp.");
                if (String.IsNullOrWhiteSpace(c.expectedName) || String.IsNullOrWhiteSpace(c.newName) || c.newName.Length > 255 || c.newName != c.newName.Trim() || !names.Add(c.newName))
                    throw new ArgumentException("Tên view trống, quá dài, thừa khoảng trắng hoặc bị trùng.");
                var before = Regex.Matches(c.expectedName, "[0-9]+").Cast<Match>().Select(x => x.Value);
                var after = Regex.Matches(c.newName, "[0-9]+").Cast<Match>().Select(x => x.Value);
                if (!before.SequenceEqual(after)) throw new ArgumentException("Tên mới phải giữ nguyên số thứ tự, kể cả số 0 ở đầu.");
            }
        }
    }
}

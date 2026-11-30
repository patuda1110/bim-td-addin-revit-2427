using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class EmptyTagsPreview
    {
        const int CacheLimit = 8;
        readonly int previewPixels;
        readonly Document document;
        readonly Dictionary<ElementId, BitmapSource> images = new Dictionary<ElementId, BitmapSource>();
        readonly Queue<ElementId> cachedIds = new Queue<ElementId>();

        internal EmptyTagsPreview(Document document, int previewPixels = 1500)
        {
            this.document = document;
            this.previewPixels = previewPixels;
        }

        internal ImageSource Get(ElementId viewId)
        {
            BitmapSource image;
            if (images.TryGetValue(viewId, out image)) return image;
            image = Export(viewId);
            if (image == null) return null;
            if (images.Count == CacheLimit) images.Remove(cachedIds.Dequeue());
            images.Add(viewId, image);
            cachedIds.Enqueue(viewId);
            return image;
        }

        BitmapSource Export(ElementId viewId)
        {
            string folder = null;
            try
            {
                var view = document.GetElement(viewId) as View;
                if (view == null || view.IsTemplate) return null;
                folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "btd-annotation-preview-" + Guid.NewGuid().ToString("N"))).FullName;
                var bounds = view.Outline;
                using (var options = new ImageExportOptions
                {
                    ExportRange = ExportRange.SetOfViews,
                    FilePath = Path.Combine(folder, "preview"),
                    FitDirection = bounds != null && bounds.Max.V - bounds.Min.V > bounds.Max.U - bounds.Min.U
                        ? FitDirectionType.Vertical : FitDirectionType.Horizontal,
                    ZoomType = ZoomFitType.FitToPage,
                    PixelSize = previewPixels,
                    HLRandWFViewsFileType = ImageFileType.PNG,
                    ShadowViewsFileType = ImageFileType.PNG
                })
                {
                    options.SetViewsAndSheets(new[] { viewId });
                    document.ExportImage(options);
                }
                // Revit appends the view or sheet name to the requested path.
                var file = Directory.EnumerateFiles(folder, "*.png").FirstOrDefault();
                if (file == null) return null;
                using (var stream = File.OpenRead(file))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (FileFormatException) { return null; }
            catch (NotSupportedException) { return null; }
            finally
            {
                if (folder != null) DeleteExport(folder);
            }
        }

        static void DeleteExport(string folder)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
                Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

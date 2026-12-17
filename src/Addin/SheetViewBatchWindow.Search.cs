using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace BimTd.Revit
{
    internal sealed class SheetViewSearchChoice<T>
    {
        internal SheetViewSearchChoice(T value, string caption) { Value = value; Caption = caption; }
        public T Value { get; private set; }
        public string Caption { get; private set; }
    }

    internal interface ISheetViewSearchEditor
    {
        string ChosenCaption { get; }
        event EventHandler SearchChoiceAccepted;
    }

    internal sealed class SheetViewSearchCombo<T> : ComboBox, ISheetViewSearchEditor
    {
        readonly ListCollectionView view;
        TextBox editor;
        bool refreshing;
        bool searchQueued;
        int editVersion;

        internal SheetViewSearchCombo(IList<SheetViewSearchChoice<T>> choices)
        {
            AutoSelectSingleMatch = true;
            IsEditable = true;
            IsTextSearchEnabled = false;
            IsSynchronizedWithCurrentItem = false;
            StaysOpenOnEdit = true;
            VerticalContentAlignment = VerticalAlignment.Center;
            MaxDropDownHeight = 320;
            DisplayMemberPath = "Caption";
            TextSearch.SetTextPath(this, "Caption");
            var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
            ItemsPanel = new ItemsPanelTemplate(panel);
            ScrollViewer.SetCanContentScroll(this, true);
            view = new ListCollectionView((System.Collections.IList)choices);
            ItemsSource = view;
        }

        internal SheetViewSearchChoice<T> Choice { get { return SelectedItem as SheetViewSearchChoice<T>; } }
        internal Func<SheetViewSearchChoice<T>> RestoreChoice { get; set; }
        internal bool AutoSelectSingleMatch { get; set; }
        internal bool TintEditor { get; set; }
        internal bool AllowCustomText { get; set; }
        public event EventHandler SearchChoiceAccepted;
        string ISheetViewSearchEditor.ChosenCaption
        {
            get
            {
                if (AllowCustomText) return editor == null ? Text : editor.Text;
                var choice = ExactChoice();
                return choice == null ? null : choice.Caption;
            }
        }

        internal SheetViewSearchChoice<T> ExactChoice()
        {
            string text = (editor == null ? Text : editor.Text) ?? "";
            if (Choice != null && string.Equals(Choice.Caption, text, StringComparison.Ordinal)) return Choice;
            return view.SourceCollection.Cast<SheetViewSearchChoice<T>>().FirstOrDefault(choice =>
                string.Equals(choice.Caption, text.Trim(), StringComparison.CurrentCultureIgnoreCase));
        }

        internal bool CancelSearch()
        {
            if (RestoreChoice == null) return false;
            var choice = RestoreChoice();
            if (!IsDropDownOpen && string.Equals(Text, choice == null ? "" : choice.Caption, StringComparison.Ordinal))
                return false;
            IsDropDownOpen = false;
            RestoreLastChoice();
            return true;
        }

        public override void OnApplyTemplate()
        {
            if (editor != null) editor.TextChanged -= QueueSearch;
            base.OnApplyTemplate();
            editor = GetTemplateChild("PART_EditableTextBox") as TextBox;
            if (editor != null)
            {
                // The editable ComboBox template paints a separate background behind the text.
                var surface = System.Windows.Media.VisualTreeHelper.GetParent(editor) as Border;
                if (TintEditor && surface != null)
                    surface.SetBinding(Border.BackgroundProperty, new Binding("Background") { Source = this });
                editor.SetCurrentValue(VerticalContentAlignmentProperty, VerticalContentAlignment);
                editor.TextChanged += QueueSearch;
            }
        }

        protected override void OnDropDownOpened(EventArgs e)
        {
            base.OnDropDownOpened(e);
            if (refreshing || Choice == null || view.Filter == null) return;
            var choice = Choice;
            refreshing = true;
            try
            {
                view.Filter = null;
                if (SelectedItem != choice) SelectedItem = choice;
            }
            finally { refreshing = false; }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            editVersion++;
            if (e.Key == Key.Escape && IsDropDownOpen && CancelSearch())
            {
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && IsDropDownOpen && Choice == null)
            {
                if (AutoSelectSingleMatch && Items.Count == 1)
                {
                    SelectedIndex = 0;
                    IsDropDownOpen = false;
                    var accepted = SearchChoiceAccepted;
                    if (accepted != null) accepted(this, EventArgs.Empty);
                    e.Handled = true;
                }
                else if (!AutoSelectSingleMatch)
                    IsDropDownOpen = false;
            }
            base.OnPreviewKeyDown(e);
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            QueueChoiceRestore();
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            QueueChoiceRestore();
        }

        void QueueChoiceRestore()
        {
            if (RestoreChoice == null) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (IsLoaded && !IsKeyboardFocusWithin && !IsDropDownOpen) RestoreLastChoice();
            }));
        }

        void RestoreLastChoice()
        {
            var choice = RestoreChoice();
            var caption = choice == null ? "" : choice.Caption;
            refreshing = true;
            try
            {
                if (view.Filter != null) view.Filter = null;
                if (Choice != choice) SetCurrentValue(SelectedItemProperty, choice);
                if (Text != caption) SetCurrentValue(TextProperty, caption);
            }
            finally { refreshing = false; }
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            editVersion++;
            base.OnPreviewMouseDown(e);
        }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e)
        {
            if (!refreshing) editVersion++;
            base.OnSelectionChanged(e);
        }

        void QueueSearch(object sender, TextChangedEventArgs args)
        {
            if (refreshing) return;
            editVersion++;
            if (searchQueued) return;
            searchQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                searchQueued = false;
                ApplySearch();
            }));
        }

        void ApplySearch()
        {
            if (editor == null || !IsLoaded) return;
            string text = editor.Text;
            if (Choice != null && string.Equals(Choice.Caption, text, StringComparison.Ordinal)) return;
            string[] words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            Predicate<object> filter = item => words.All(word =>
                ((SheetViewSearchChoice<T>)item).Caption.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
            int start = editor.SelectionStart;
            int length = editor.SelectionLength;
            int version = editVersion;
            bool open = false;
            refreshing = true;
            try
            {
                if (Choice != null) SelectedItem = null;
                if (words.Length == 0) view.Filter = null;
                else if (!view.Cast<object>().SequenceEqual(view.SourceCollection.Cast<object>().Where(item => filter(item))))
                    view.Filter = filter;
                if (Text != text) SetCurrentValue(TextProperty, text);
                if (editor.IsKeyboardFocused)
                {
                    open = words.Length > 0 && Items.Count > 0 && !IsDropDownOpen;
                    IsDropDownOpen = words.Length > 0 && Items.Count > 0;
                    RestoreSelection(start, length);
                }
            }
            finally { refreshing = false; }
            if (open)
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                    if (version == editVersion && editor != null && editor.IsKeyboardFocused && editor.Text == text)
                        RestoreSelection(start, length);
                }));
        }

        void RestoreSelection(int start, int length)
        {
            start = Math.Min(start, editor.Text.Length);
            length = Math.Min(length, editor.Text.Length - start);
            if (editor.SelectionStart != start || editor.SelectionLength != length) editor.Select(start, length);
        }
    }
}

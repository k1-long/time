using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media.Animation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TimeFlow.Infrastructure.Persistence;
namespace TimeFlow.App;

public sealed partial class ProbeWindow
{
    private TodoStore todoStore = null!;
    private readonly StackPanel todoPanel = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel todoRows = new();
    private readonly TextBox todoEditor = new() { MaxLength = 200 };
    private readonly TextBlock todoSummary = Label("", Token("Size11"), true);
    private readonly TextBlock todoError = Label("", Token("Size11"), true);
    private readonly StackPanel lowerPanel = new();
    private Task todoOperation = Task.CompletedTask;
    private string? editingTodo;
    private bool todoBusy, completedExpanded;
    private IReadOnlyList<TodoItem> todoItems = Array.Empty<TodoItem>();
    private readonly TextBlock todoPlaceholder = Label("添加一个任务…", Token("Size12"), true);

    private void BuildTodos(string databasePath)
    {
        todoStore = new TodoStore(databasePath);
        var tabs = new DockPanel { Margin = Inset("SettingGap") };
        tabs.Children.Add(Label("待办",Token("SectionSize")));
        var add = ActionButton("＋", "新增任务", async () => { SelectLower(true); await todoOperation; EditTodo(null); });
        DockPanel.SetDock(add, Dock.Right); tabs.Children.Add(add);
        lowerPanel.Children.Add(tabs); sheet.Children.Add(lowerPanel);
        lowerPanel.Children.Add(overview); lowerPanel.Children.Add(todoPanel); todoPanel.Visibility = Visibility.Visible;
        todoEditor.Style = (Style)FindResource("TodoInput");
        todoEditor.ToolTip = "输入任务，回车保存，Esc取消（最多200字）";
        todoEditor.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; CommitTodo(); }
            if (e.Key == Key.Escape) { e.Handled = true; CancelTodoEdit(); }
        };
        var input = new Grid(); input.Children.Add(todoEditor);
        todoPlaceholder.IsHitTestVisible = false; todoPlaceholder.Margin = Inset("TodoPlaceholderInset");
        input.Children.Add(todoPlaceholder); todoPanel.Children.Add(input);
        todoEditor.TextChanged += (_, _) => todoPlaceholder.Visibility = todoEditor.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        todoPanel.Children.Add(new ScrollViewer { Height = 84, Content = todoRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        todoPanel.Children.Add(todoSummary); todoError.TextWrapping = TextWrapping.Wrap; todoPanel.Children.Add(todoError);
    }
    private void SelectLower(bool tasks)
    {
        statisticsPanel.Visibility = Visibility.Collapsed; settingsPanel.Visibility = Visibility.Collapsed; lowerPanel.Visibility = Visibility.Visible;
        overview.Visibility = Visibility.Collapsed;
        todoPanel.Visibility = Visibility.Visible;
        if (tasks && !todoBusy) RunTodo(() => {});
    }
    private void EditTodo(TodoItem? item)
    {
        if (todoBusy) return;
        editingTodo = item?.Id;
        todoPlaceholder.Text = item is null ? "添加一个任务…" : "修改任务…";
        todoEditor.Text = item?.Title ?? ""; todoEditor.Visibility = Visibility.Visible;
        todoEditor.Focus(); todoEditor.SelectAll(); todoError.Text = "";
    }
    private void CancelTodoEdit()
    {
        todoEditor.Text = ""; Keyboard.ClearFocus(); editingTodo = null; todoPlaceholder.Text = "添加一个任务…";
    }
    private void CommitTodo()
    {
        if (todoBusy) return;
        string title = todoEditor.Text.Trim();
        if (title.Length == 0) { todoError.Text = "请输入任务名称。"; return; }
        if (editingTodo is { } existing)
        {
            // 编辑期间可能已勾选完成，改名只写标题。
            RunTodo(() => todoStore.Rename(existing, title), closeEditor: true);
            return;
        }

        string id = Guid.NewGuid().ToString("N");
        RunTodo(() => todoStore.Save(id, title, completed: false), closeEditor: true, continueAdding: true);
    }
    private void RunTodo(Action operation, bool closeEditor = false, bool continueAdding = false, Func<Task>? transition = null)
    {
        if (todoBusy) return;
        todoOperation = ExecuteTodo(operation, closeEditor, continueAdding, transition);
    }
    private async Task ExecuteTodo(Action operation, bool closeEditor, bool continueAdding, Func<Task>? transition)
    {
        todoBusy = true; todoPanel.IsEnabled = false;
        try
        {
            await session.Ready;
            var items = await Task.Run(() => { operation(); return todoStore.Read(); });
            if (closeEditor) CancelTodoEdit();
            if (transition is not null) await transition();
            todoItems = items; todoError.Text = ""; RenderTodos();
        }
        catch { todoError.Text = "任务未能保存或读取，请稍后重试。"; }
        finally
        {
            todoBusy = false; todoPanel.IsEnabled = true;
            if (continueAdding && todoError.Text.Length == 0)
            {
                editingTodo = null; todoPlaceholder.Text = "添加一个任务…";
                todoEditor.Focus();
            }
        }
    }
    private void RenderTodos()
    {
        todoRows.Children.Clear();
        foreach (var item in todoItems.Where(x => !x.Completed)) AddTodoRow(item);
        int completed = todoItems.Count(x => x.Completed);
        if (completed > 0)
        {
            todoRows.Children.Add(ActionButton((completedExpanded ? "⌄ " : "› ") + $"已完成 {completed} 项", "展开或收起已完成任务", () => { completedExpanded = !completedExpanded; RenderTodos(); }));
            if (completedExpanded) foreach (var item in todoItems.Where(x => x.Completed)) AddTodoRow(item);
        }
        if (todoItems.Count == 0) todoRows.Children.Add(Label("写下第一件想做的事", Token("Size12"), true));
        todoSummary.Text = $"待办 {todoItems.Count - completed} 项 · 双击修改，右键更多";
    }
    private void AddTodoRow(TodoItem item)
    {
                var row = new DockPanel { Margin = Inset("Spacing9") };
                var check = new CheckBox { Style = (Style)FindResource("RoundTodoCheck"), IsChecked = item.Completed, VerticalAlignment = VerticalAlignment.Center, Margin = Inset("TodoCheckGap") };
                check.ToolTip = item.Completed ? "恢复待办" : "标记完成";
                DockPanel.SetDock(check, Dock.Left); row.Children.Add(check);
                var name = Label(item.Title, Token("Size12"), item.Completed); name.ToolTip = item.Title;
                if (item.Completed) { name.TextDecorations = TextDecorations.Strikethrough; row.Opacity = 0.65; }
                name.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) { e.Handled = true; EditTodo(item); } };
                check.Click += (_, _) =>
                {
                    check.IsChecked = item.Completed;
                    // 保存成功后才显示完成反馈，失败保留原状态；过渡结束后再重新分组。
                    RunTodo(() => todoStore.SetCompleted(item.Id, !item.Completed), transition: item.Completed ? null : async () =>
                    {
                        check.IsChecked = true; name.TextDecorations = TextDecorations.Strikethrough;
                        if (SystemParameters.ClientAreaAnimation)
                        {
                            row.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(Token("TodoCompletionMs"))));
                            await Task.Delay((int)Token("TodoCompletionMs"));
                        }
                    });
                };
                var menu = new ContextMenu { Style = (Style)FindResource("PopupMenu") };
                var edit = new MenuItem { Header = "修改", Style = (Style)FindResource("FunctionMenuItem") };
                edit.Click += (_, _) => EditTodo(item);
                var delete = new MenuItem { Header = "删除", Style = (Style)FindResource("FunctionMenuItem") };
                delete.Click += (_, _) =>
                {
                    // 删除只作用于已选任务，确认期间保持组件展开。
                    todoDialogOpen = true;
                    try { if (MessageBox.Show(this, "删除这条任务？", "删除任务", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) RunTodo(() => todoStore.Delete(item.Id), editingTodo == item.Id); }
                    finally { todoDialogOpen = false; if (!PointerWithinSurface()) leaveTimer.Start(); }
                };
                menu.Items.Add(edit); menu.Items.Add(delete);
                menu.Opened += (_, _) => { todoDialogOpen = true; leaveTimer.Stop(); };
                menu.Closed += (_, _) => { todoDialogOpen = false; if (!PointerWithinSurface()) leaveTimer.Start(); };
                row.ContextMenu = menu; row.Children.Add(name); todoRows.Children.Add(row);
    }
    private bool todoDialogOpen;
}

// WPF 与 WinForms 同开（UseWPF + UseWindowsForms）时，隐式 usings 带进两套同名类型。
// 这里统一别名到 WPF 版本（本项目 UI 全部是 WPF）；确需 WinForms 版本处（托盘 Application）已全限定。
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading.Tasks;

global using Application = System.Windows.Application;
global using Brushes = System.Windows.Media.Brushes;
global using Button = System.Windows.Controls.Button;
global using CheckBox = System.Windows.Controls.CheckBox;
global using Cursors = System.Windows.Input.Cursors;
global using DataFormats = System.Windows.DataFormats;
global using DragDropEffects = System.Windows.DragDropEffects;
global using DragEventArgs = System.Windows.DragEventArgs;
global using HorizontalAlignment = System.Windows.HorizontalAlignment;
global using Image = System.Windows.Controls.Image;
global using KeyEventArgs = System.Windows.Input.KeyEventArgs;
global using ListBox = System.Windows.Controls.ListBox;
global using ListBoxItem = System.Windows.Controls.ListBoxItem;
global using MessageBox = System.Windows.MessageBox;
global using Orientation = System.Windows.Controls.Orientation;
global using Point = System.Windows.Point;
global using TextBox = System.Windows.Controls.TextBox;
global using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;

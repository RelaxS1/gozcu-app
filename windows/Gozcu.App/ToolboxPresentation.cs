using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

static class ToolboxPresentation
{
    public static ToolboxLayout Layout => ToolboxCatalog.Shared.Layout;
    public static readonly Brush Canvas = BrushFor(Layout.Background);
    public static readonly Brush Sidebar = BrushFor(Layout.Sidebar);
    public static readonly Brush Card = BrushFor(Layout.Card);
    public static readonly Brush Stroke = BrushFor(Layout.Border);
    public static readonly Brush Selection = BrushFor(Layout.Selection);
    public static readonly Brush Text = BrushFor(Layout.Text);
    public static readonly Brush Secondary = BrushFor(Layout.Secondary);
    static readonly Dictionary<string, (PathGeometry Geometry, Brush Tint)> Symbols = ToolboxCatalog.Shared.Tools
        .ToDictionary(tool => tool.Id, tool => (GeometryFor(tool), BrushFor(tool.Tint)));
    static readonly ControlTemplate CardTemplate = CreateTemplate("14", true);
    static readonly ControlTemplate RowTemplate = CreateTemplate("9", false);

    public static Border Icon(ToolboxTool tool, double size)
    {
        var symbol = Symbols[tool.Id];
        var drawing = new System.Windows.Controls.Canvas { Width = 24, Height = 24 };
        drawing.Children.Add(new System.Windows.Shapes.Path
        {
            Data = symbol.Geometry, Stroke = Brushes.White, StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        });
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * .24), Background = symbol.Tint,
            Child = new Viewbox { Width = size * .6, Height = size * .6, Child = drawing, IsHitTestVisible = false },
        };
    }

    public static Button Row(ToolboxTool tool, Action open)
    {
        var button = Ui.Button(Ui.Row(10, Icon(tool, 24), Ui.Text(tool.Title, 13, color: Text)), open);
        button.Template = RowTemplate;
        button.Padding = new Thickness(8, 6, 8, 6);
        button.Margin = new Thickness(0, 0, 0, 2);
        button.BorderThickness = new Thickness(0);
        button.Background = Brushes.Transparent;
        button.Tag = Selection;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        return button;
    }

    public static Button HomeCard(ToolboxTool tool, Action open)
    {
        var icon = Icon(tool, 44);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        var title = Ui.Text(tool.Title, 15, FontWeights.SemiBold, Text, wrap: true);
        var detail = Ui.Text(tool.Detail ?? "", 12, color: Secondary, wrap: true);
        var button = Ui.Button(Ui.Column(10, icon, Ui.Column(3, title, detail)), open);
        button.Template = CardTemplate;
        button.Padding = new Thickness(16);
        button.Margin = new Thickness(0, 0, Layout.Gap, Layout.Gap);
        button.MinHeight = Layout.CardSize;
        button.Background = Card;
        button.BorderBrush = Stroke;
        button.BorderThickness = new Thickness(1);
        button.Tag = Symbols[tool.Id].Tint;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.VerticalAlignment = VerticalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Top;
        return button;
    }

    static Brush BrushFor(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    static PathGeometry GeometryFor(ToolboxTool tool)
    {
        var geometry = new PathGeometry();
        foreach (var line in tool.Lines)
        {
            if (line.Length < 4) continue;
            var figure = new PathFigure { StartPoint = new Point(line[0], line[1]), IsFilled = false };
            for (var i = 2; i + 1 < line.Length; i += 2)
                figure.Segments.Add(new LineSegment(new Point(line[i], line[i + 1]), true));
            geometry.Figures.Add(figure);
        }
        geometry.Freeze();
        return geometry;
    }

    static ControlTemplate CreateTemplate(string radius, bool strokeHover)
    {
        var hoverProperty = strokeHover ? "BorderBrush" : "Background";
        return (ControlTemplate)XamlReader.Parse($$$"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
              <Border Name="Surface" CornerRadius="{{{radius}}}" Background="{TemplateBinding Background}"
                      BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"
                      Padding="{TemplateBinding Padding}">
                <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
                                  VerticalAlignment="{TemplateBinding VerticalContentAlignment}" />
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                  <Setter TargetName="Surface" Property="{{{hoverProperty}}}" Value="{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}" />
                </Trigger>
                <Trigger Property="IsKeyboardFocused" Value="True">
                  <Setter TargetName="Surface" Property="{{{hoverProperty}}}" Value="{Binding Tag, RelativeSource={RelativeSource TemplatedParent}}" />
                </Trigger>
                <Trigger Property="IsPressed" Value="True">
                  <Setter TargetName="Surface" Property="Opacity" Value="0.8" />
                </Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """);
    }
}

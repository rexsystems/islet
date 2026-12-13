using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

// Islet's own icons on a 24 unit grid: solid and rounded, coloured by whatever text colour they sit in.
class Icon : Viewbox
{
    const string Speaker = "M4,9.5 L7,9.5 L12,5.5 L12,18.5 L7,14.5 L4,14.5 Z";
    const string Near = "M15.5,9.2 C17,10.8 17,13.2 15.5,14.8";
    const string Far = "M18,6.5 C21.2,9.6 21.2,14.4 18,17.5";
    const string Heart = "M12,19.5 C5,15 3.5,11.5 3.5,9 C3.5,6.2 5.6,4.5 8,4.5 C9.8,4.5 11.3,5.6 12,7 C12.7,5.6 14.2,4.5 16,4.5 C18.4,4.5 20.5,6.2 20.5,9 C20.5,11.5 19,15 12,19.5 Z";
    const string Loop = "M7,7 L16,7 C18.5,7 20,9 20,11.5 M17,17 L8,17 C5.5,17 4,15 4,12.5 M14.5,4.5 L17,7 L14.5,9.5 M9.5,14.5 L7,17 L9.5,19.5";

    readonly Canvas canvas = new Canvas { Width = 24, Height = 24 };
    string kind;

    public Icon(string kind, double size)
    {
        Width = Height = size;
        Child = canvas;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Kind = kind;
    }

    public string Kind
    {
        set
        {
            if (kind == value) return;
            kind = value;
            canvas.Children.Clear();
            switch (value)
            {
                case "play": Solid("M8,5 L19,12 L8,19 Z", 3); break;
                case "pause": Solid("M7,5.5 L9,5.5 L9,18.5 L7,18.5 Z M15,5.5 L17,5.5 L17,18.5 L15,18.5 Z", 3); break;
                case "next": Solid("M3.5,7 L11,12 L3.5,17 Z M13,7 L20.5,12 L13,17 Z", 2.6); break;
                case "previous": Solid("M20.5,7 L13,12 L20.5,17 Z M11,7 L3.5,12 L11,17 Z", 2.6); break;
                case "quiet": Solid(Speaker, 2); Line(Near, 2); break;
                case "loud": Solid(Speaker, 2); Line(Near, 2); Line(Far, 2); break;
                case "mute": Solid(Speaker, 2); Line("M15.5,9.5 L20.5,14.5 M20.5,9.5 L15.5,14.5", 2); break;
                case "stop": Solid("M7.5,7.5 L16.5,7.5 L16.5,16.5 L7.5,16.5 Z", 3); break;
                case "power": Line("M12,3.5 L12,11", 2.4); Line("M7.6,6.4 C2.6,10 4,20.5 12,20.5 C20,20.5 21.4,10 16.4,6.4", 2.4); break;
                case "gear": Solid(Gear(), 1.4); break;
                case "copy": Line("M9,9 L20,9 L20,20 L9,20 Z", 2.2); Line("M15,4 L4,4 L4,15", 2.2); break;
                case "music": Line("M10,17 L10,6 L19,4 L19,15", 2.2); Solid("M10,17.5 A3,2.5 0 1 1 4,17.5 A3,2.5 0 1 1 10,17.5 Z M19,15.5 A3,2.5 0 1 1 13,15.5 A3,2.5 0 1 1 19,15.5 Z", 0.5); break;
                case "heart": Line(Heart, 2.2); break;
                case "heart-full": Solid(Heart, 2.2); break;
                case "shuffle": Line("M4,7 L7,7 C11,7 13,17 17,17 L19,17 M4,17 L7,17 C11,17 13,7 17,7 L19,7", 2.2); Line("M17,4.5 L20,7 L17,9.5 M17,14.5 L20,17 L17,19.5", 2.2); break;
                case "repeat": Line(Loop, 2.2); break;
                case "repeat-one": Line(Loop, 2.2); Line("M11,10.5 L12.5,9.5 L12.5,15", 2); break;
                case "server": Line("M5,4.5 L19,4.5 L19,10 L5,10 Z M5,14 L19,14 L19,19.5 L5,19.5 Z", 2.2); Line("M8,7.25 L8.1,7.25 M8,16.75 L8.1,16.75", 2.6); break;
                case "back": Line("M15,5 L8,12 L15,19", 2.8); break;
                case "minus": Line("M7,12 L17,12", 2.4); break;
                case "plus": Line("M7,12 L17,12 M12,7 L12,17", 2.4); break;
                case "flag": Line("M6,20.5 L6,4 M6,4.5 L17.5,4.5 L14.5,8.75 L17.5,13 L6,13", 2.2); break;
            }
        }
    }

    // Eight teeth around a hub; the even-odd rule cuts the centre hole.
    static string Gear()
    {
        var path = new StringBuilder("F0 ");
        for (int tooth = 0; tooth < 8; tooth++)
        {
            double middle = tooth * Math.PI / 4;
            double[] angles = { middle - 0.27, middle - 0.16, middle + 0.16, middle + 0.27 };
            double[] radii = { 7.4, 10, 10, 7.4 };
            for (int i = 0; i < 4; i++)
                path.AppendFormat(CultureInfo.InvariantCulture, "{0}{1:0.##},{2:0.##} ", tooth == 0 && i == 0 ? "M" : "L",
                    12 + radii[i] * Math.Cos(angles[i]), 12 + radii[i] * Math.Sin(angles[i]));
        }
        return path + "Z M15.2,12 A3.2,3.2 0 1 1 8.8,12 A3.2,3.2 0 1 1 15.2,12 Z";
    }

    void Solid(string data, double rounding) { Add(data, rounding, true); }
    void Line(string data, double width) { Add(data, width, false); }

    void Add(string data, double width, bool filled)
    {
        var shape = new Path { Data = Geometry.Parse(data), StrokeThickness = width, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        var ink = new Binding { Path = new PropertyPath("(0)", TextElement.ForegroundProperty),
            RelativeSource = new RelativeSource(RelativeSourceMode.Self) };
        shape.SetBinding(Shape.StrokeProperty, ink);
        if (filled) shape.SetBinding(Shape.FillProperty, ink);
        canvas.Children.Add(shape);
    }
}

using Microsoft.UI.Xaml.Data;

using Duration = MeetingTranscriber.Domain.Time.Duration;

namespace MeetingTranscriber.App.Converters;

public sealed class TrackTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        DisplayFormatter.Long(Duration.FromMilliseconds((long)Math.Max(0, System.Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture))));

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("A track's time is read, never typed.");
}

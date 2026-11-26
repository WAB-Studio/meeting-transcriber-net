using System.Collections.ObjectModel;

namespace MeetingTranscriber.App.Helpers;

public static class CollectionExtensions
{
    public static void Sync<T, TKey>(this ObservableCollection<T> rows, IReadOnlyList<T> fresh, Func<T, TKey> key)
        where TKey : notnull
    {
        var kept = fresh.Select(key).ToHashSet();

        for (var i = rows.Count - 1; i >= 0; i--)
        {
            if (!kept.Contains(key(rows[i])))
            {
                rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < fresh.Count; i++)
        {
            var wanted = key(fresh[i]);
            var at = i;

            while (at < rows.Count && !EqualityComparer<TKey>.Default.Equals(key(rows[at]), wanted))
            {
                at++;
            }

            if (at == rows.Count)
            {
                rows.Insert(i, fresh[i]);
                continue;
            }

            if (at != i)
            {
                rows.Move(at, i);
            }

            if (rows[i]!.ToString() != fresh[i]!.ToString())
            {
                rows[i] = fresh[i];
            }
        }
    }
}

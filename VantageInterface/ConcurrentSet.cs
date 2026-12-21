using System.Collections;

namespace VantageInterface;

/// <summary>
/// A thread-safe set optimized for enumerating a small number of items. Each enumeration uses a snapshot of the set.
/// </summary>
/// <typeparam name="T">The type of item in the set.</typeparam>
public class ConcurrentSet<T> : IEnumerable<T>
{
    private volatile T[] _items = Array.Empty<T>();
    private readonly object _syncLock = new();

    /// <summary>
    /// Adds an item if it is absent from the set.
    /// </summary>
    /// <param name="item">The item to add.</param>
    public void Add(T item)
    {
        lock (_syncLock) {
            int index = Array.IndexOf(_items, item);
            if (index == -1) {
                var newItems = new T[_items.Length + 1];
                Array.Copy(_items, newItems, _items.Length);
                newItems[_items.Length] = item;
                _items = newItems;
            }
        }
    }

    /// <summary>
    /// Removes an item from the set.
    /// </summary>
    /// <param name="item">The item to remove.</param>
    /// <returns><see langword="true"/> if the item was removed.</returns>
    public bool Remove(T item)
    {
        lock (_syncLock) {
            int index = Array.IndexOf(_items, item);
            if (index == -1) {
                return false;
            }

            var newItems = new T[_items.Length - 1];
            Array.Copy(_items, 0, newItems, 0, index);
            Array.Copy(_items, index + 1, newItems, index, _items.Length - index - 1);
            _items = newItems;
            return true;
        }
    }

    /// <summary>
    /// Returns an enumerator over a snapshot of the set.
    /// </summary>
    /// <returns>An enumerator for the items in the snapshot.</returns>
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}

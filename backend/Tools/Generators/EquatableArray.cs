using System.Collections;

namespace Generators
{
    // Value-equal list for incremental generator pipelines: a step whose output equals the previous one
    // stops the pipeline there (the source is not regenerated).
    public sealed class EquatableArray<T> : IEquatable<EquatableArray<T>>, IReadOnlyList<T> where T : IEquatable<T>
    {
        public EquatableArray(IEnumerable<T> items)
        {
            _items = items.ToArray();
        }

        private readonly T[] _items;

        public int Count => _items.Length;
        public T this[int index] => _items[index];

        public bool Equals(EquatableArray<T>? other)
        {
            if (other == null || other._items.Length != _items.Length)
                return false;

            for (var i = 0; i < _items.Length; i++)
            {
                if (_items[i].Equals(other._items[i]) == false)
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as EquatableArray<T>);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = _items.Length;

                foreach (var item in _items)
                    hash = hash * 31 + item.GetHashCode();

                return hash;
            }
        }

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }
}

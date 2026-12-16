using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace CardanoSharp.Wallet.Models.Ledger
{
    internal sealed class OrderedMap<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue> where TKey : notnull
    {
        private readonly List<TKey> order = new List<TKey>();
        private readonly Dictionary<TKey, TValue> values = new Dictionary<TKey, TValue>();

        public OrderedMap() { }

        public OrderedMap(IEnumerable<KeyValuePair<TKey, TValue>> entries)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            foreach (var entry in entries) Add(entry.Key, entry.Value);
        }

        public TValue this[TKey key]
        {
            get => values[key];
            set
            {
                if (!values.ContainsKey(key)) order.Add(key);
                values[key] = value;
            }
        }

        public int Count => order.Count;
        public bool IsReadOnly => false;
        public ICollection<TKey> Keys => order.AsReadOnly();
        public ICollection<TValue> Values => order.Select(x => values[x]).ToList().AsReadOnly();
        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

        public void Add(TKey key, TValue value)
        {
            values.Add(key, value);
            order.Add(key);
        }

        public bool Remove(TKey key) => values.Remove(key) && order.Remove(key);
        public bool ContainsKey(TKey key) => values.ContainsKey(key);
        public bool TryGetValue(TKey key, out TValue value) => values.TryGetValue(key, out value!);
        public void Clear() { values.Clear(); order.Clear(); }
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() =>
            order.Select(x => new KeyValuePair<TKey, TValue>(x, values[x])).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> item) => Add(item.Key, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> item) =>
            values.TryGetValue(item.Key, out var value) && EqualityComparer<TValue>.Default.Equals(value, item.Value);
        bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> item) =>
            ((ICollection<KeyValuePair<TKey, TValue>>)this).Contains(item) && Remove(item.Key);
        void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
        {
            foreach (var key in order) array[arrayIndex++] = new KeyValuePair<TKey, TValue>(key, values[key]);
        }
    }
}

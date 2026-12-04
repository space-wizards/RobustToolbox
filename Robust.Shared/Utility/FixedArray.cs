using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using JetBrains.Annotations;
#pragma warning disable 169

namespace Robust.Shared.Utility
{
    /// <summary>
    /// Fixed size array stack allocation helpers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This helper class can be used to work around the limitation that <c>stackalloc</c>
    /// cannot be used with ref types.
    /// </para>
    /// <para>
    /// To use, call it like so:
    /// <code>
    /// var span = FixedArray.Alloc32&lt;object&gt;(out _);
    /// </code>
    /// There is an <c>out</c> parameter that you should probably always discard (as shown in the example).
    /// This is so that stack space is properly allocated in your stack frame.
    /// </para>
    /// <para>
    /// Do NOT under ANY CIRCUMSTANCE return the span given up the stack in any way.
    /// You will break the GC and stack and (worst of all) I will shed you.
    /// </para>
    /// <para>
    /// This class cannot be used with variable size allocations.
    /// Just allocate a we'll-never-need-more bound like 128 and slim it down.
    /// </para>
    /// </remarks>
    [PublicAPI]
    [SuppressMessage("ReSharper", "ArrangeObjectCreationWhenTypeNotEvident")]
    internal static class FixedArray
    {
        public static Span<T> Alloc2<T>(out FixedArray2<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }

        public static Span<T> Alloc4<T>(out FixedArray4<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }

        public static Span<T> Alloc8<T>(out FixedArray8<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }

        public static Span<T> Alloc16<T>(out FixedArray16<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }

        public static Span<T> Alloc32<T>(out FixedArray32<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }

        public static Span<T> Alloc64<T>(out FixedArray64<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }

        public static Span<T> Alloc128<T>(out FixedArray128<T> discard)
        {
            discard = new();
            return discard.AsSpan;
        }
    }

    [InlineArray(2)]
    internal struct FixedArray2<T> : IEquatable<FixedArray2<T>>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 2);

        internal FixedArray2(T x0, T x1)
        {
            _element0 = x0;
            this[1] = x1;
        }

        public bool Equals(FixedArray2<T> other)
        {
            for (var i = 0; i < 2; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(this[i], other[i]))
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is FixedArray2<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(this[0], this[1]);
        }
    }

    [InlineArray(4)]
    internal struct FixedArray4<T> : IEquatable<FixedArray4<T>>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 4);

        internal FixedArray4(T x0, T x1, T x2, T x3)
        {
            _element0 = x0;
            this[1] = x1;
            this[2] = x2;
            this[3] = x3;
        }

        public bool Equals(FixedArray4<T> other)
        {
            for (var i = 0; i < 4; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(this[i], other[i]))
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is FixedArray4<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(this[0], this[1], this[2], this[3]);
        }
    }

    [InlineArray(8)]
    internal struct FixedArray8<T> : IEquatable<FixedArray8<T>>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 8);

        internal FixedArray8(T x0, T x1, T x2, T x3, T x4, T x5, T x6, T x7)
        {
            _element0 = x0;
            this[1] = x1;
            this[2] = x2;
            this[3] = x3;
            this[4] = x4;
            this[5] = x5;
            this[6] = x6;
            this[7] = x7;
        }

        public bool Equals(FixedArray8<T> other)
        {
            for (var i = 0; i < 8; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(this[i], other[i]))
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is FixedArray8<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(this[0], this[1], this[2], this[3], this[4], this[5], this[6], this[7]);
        }
    }

    [InlineArray(16)]
    internal struct FixedArray16<T>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 16);
    }

    [InlineArray(32)]
    internal struct FixedArray32<T>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 32);
    }

    [InlineArray(64)]
    internal struct FixedArray64<T>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 64);
    }

    [InlineArray(128)]
    internal struct FixedArray128<T>
    {
        private T _element0;

        public Span<T> AsSpan => MemoryMarshal.CreateSpan(ref _element0, 128);
    }
}

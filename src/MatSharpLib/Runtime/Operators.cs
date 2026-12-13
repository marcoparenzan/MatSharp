// Copyright (c) 2026 Marco Parenzan
// Licensed under the MIT License. See the LICENSE file in the project root.
using System.Numerics;
using MathemaSharp.Arrays;

namespace MatSharpLib.Runtime;

// MATLAB's binary operators as operator types, one definition for the double engine and for the typed (generic math) values.
// Comparisons and logical operators give 1 or 0, the storage of a logical value.

readonly struct Plus<T> : IBinaryOperator<T, T, T> where T : INumberBase<T> { public static T Invoke(T x, T y) => x + y; }
readonly struct Minus<T> : IBinaryOperator<T, T, T> where T : INumberBase<T> { public static T Invoke(T x, T y) => x - y; }
readonly struct Times<T> : IBinaryOperator<T, T, T> where T : INumberBase<T> { public static T Invoke(T x, T y) => x * y; }
readonly struct Over<T> : IBinaryOperator<T, T, T> where T : INumberBase<T> { public static T Invoke(T x, T y) => x / y; }
readonly struct Under<T> : IBinaryOperator<T, T, T> where T : INumberBase<T> { public static T Invoke(T x, T y) => y / x; }
readonly struct Raised : IBinaryOperator<double, double, double> { public static double Invoke(double x, double y) => Math.Pow(x, y); }

readonly struct Equal<T> : IBinaryOperator<T, T, double> where T : INumberBase<T> { public static double Invoke(T x, T y) => x == y ? 1 : 0; }
readonly struct Unequal<T> : IBinaryOperator<T, T, double> where T : INumberBase<T> { public static double Invoke(T x, T y) => x != y ? 1 : 0; }
readonly struct Less<T> : IBinaryOperator<T, T, double> where T : IComparisonOperators<T, T, bool> { public static double Invoke(T x, T y) => x < y ? 1 : 0; }
readonly struct LessOrEqual<T> : IBinaryOperator<T, T, double> where T : IComparisonOperators<T, T, bool> { public static double Invoke(T x, T y) => x <= y ? 1 : 0; }
readonly struct Greater<T> : IBinaryOperator<T, T, double> where T : IComparisonOperators<T, T, bool> { public static double Invoke(T x, T y) => x > y ? 1 : 0; }
readonly struct GreaterOrEqual<T> : IBinaryOperator<T, T, double> where T : IComparisonOperators<T, T, bool> { public static double Invoke(T x, T y) => x >= y ? 1 : 0; }
readonly struct Both : IBinaryOperator<double, double, double> { public static double Invoke(double x, double y) => x != 0 && y != 0 ? 1 : 0; }
readonly struct Either : IBinaryOperator<double, double, double> { public static double Invoke(double x, double y) => x != 0 || y != 0 ? 1 : 0; }

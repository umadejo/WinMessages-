namespace WinMessages.Core;

public readonly record struct Cell(double X, double Y, double Width, double Height);

/// <summary>Reparte un rectángulo en otros con el área proporcional a cada tamaño, procurando que no salgan alargados.</summary>
public static class Treemap
{
    /// <param name="sizes">De mayor a menor. Los que no son positivos no ocupan sitio.</param>
    /// <returns>Una celda por tamaño, en el mismo orden.</returns>
    public static IReadOnlyList<Cell> Create(IReadOnlyList<long> sizes, double width, double height)
    {
        var cells = new Cell[sizes.Count];
        double left = sizes.Sum(size => (double)Math.Max(0, size));
        var (x, y, index) = (0d, 0d, 0);
        while (index < sizes.Count && sizes[index] > 0 && width > 0 && height > 0)
        {
            var scale = width * height / left;
            var side = Math.Min(width, height);

            // Se añaden a la fila mientras la proporción de la peor celda mejore.
            var (count, sum, worst) = (0, 0d, double.MaxValue);
            while (index + count < sizes.Count && sizes[index + count] > 0)
            {
                var next = sum + (sizes[index + count] * scale);
                var thickness = next / side;
                var ratio = Math.Max(thickness * thickness / (sizes[index + count] * scale), sizes[index] * scale / (thickness * thickness));
                if (count > 0 && ratio > worst)
                {
                    break;
                }

                (count, sum, worst) = (count + 1, next, ratio);
            }

            var depth = sum / side;
            var offset = 0d;
            for (var item = index; item < index + count; item++)
            {
                var length = sizes[item] * scale / depth;
                cells[item] = width >= height ? new(x, y + offset, depth, length) : new(x + offset, y, length, depth);
                offset += length;
                left -= sizes[item];
            }

            (x, y, width, height) = width >= height ? (x + depth, y, width - depth, height) : (x, y + depth, width, height - depth);
            index += count;
        }

        return cells;
    }
}

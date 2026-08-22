//-------------------------------------------------------------------------------------------------------------------------------
//   _____                       _____      _                     _____  _____   _____ __  __
//  / ____|                     / ____|    | |              /\   |  __ \|  __ \ / ____|  \/  |
// | |  __  __ _ _ __ ___   ___| |    _   _| |__   ___     /  \  | |  | | |__) | |    | \  / |
// | | |_ |/ _` | '_ ` _ \ / _ \ |   | | | | '_ \ / _ \   / /\ \ | |  | |  ___/| |    | |\/| |
// | |__| | (_| | | | | | |  __/ |___| |_| | |_) |  __/  / ____ \| |__| | |    | |____| |  | |
//  \_____|\__,_|_| |_| |_|\___|\_____\__,_|_.__/ \___| /_/    \_\_____/|_|     \_____|_|  |_|
//
//-------------------------------------------------------------------------------------------------------------------------------
// DSP Predictor Coefficient Analysis
//-------------------------------------------------------------------------------------------------------------------------------
using System;

namespace DspAdpcmTool
{
    // Coefficient analysis for Nintendo DSP ADPCM. Based on the documented
    // least-squares predictor clustering algorithm used by compatible encoders.
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    //-------------------------------------------------------------------------------------------------------------------------------
    internal static class DspAdpcmCoefficients
    {
        //-------------------------------------------------------------------------------------------------------------------------------
        internal static short[] Calculate(short[] source)
        {
            const int PredictorCount = 8;
            const int ValuesPerRecord = 3;

            int frameCount = (source.Length + 13) / 14;
            int recordCount = 0;
            short[] history = new short[28];
            short[] coefficients = new short[16];
            double[] primaryVector = new double[ValuesPerRecord];
            double[] splitVector = new double[ValuesPerRecord];
            double[] workVector = new double[ValuesPerRecord];
            double[][] matrix = CreateMatrix(ValuesPerRecord);
            double[][] bestRecords = CreateMatrix(PredictorCount);
            int[] pivotIndexes = new int[ValuesPerRecord];
            double[,] records = new double[frameCount * 2, ValuesPerRecord];

            for (int sourceOffset = 0; sourceOffset < source.Length; sourceOffset += 14)
            {
                int samplesInFrame = Math.Min(14, source.Length - sourceOffset);
                Array.Clear(history, 14, 14);
                Array.Copy(source, sourceOffset, history, 14, samplesInFrame);

                CalculateInnerProducts(primaryVector, history);
                if (Math.Abs(primaryVector[0]) > 10.0)
                {
                    CalculateOuterProducts(matrix, history);
                    bool matrixIsSingular = AnalyzeRanges(matrix, pivotIndexes, workVector);

                    if (!matrixIsSingular)
                    {
                        ApplyBidirectionalFilter(matrix, pivotIndexes, primaryVector);
                        if (!MergeQuadratic(primaryVector))
                        {
                            FinishRecord(primaryVector, records, recordCount);
                            recordCount++;
                        }
                    }
                }

                Array.Copy(history, 14, history, 0, 14);
            }

            if (recordCount == 0)
            {
                return coefficients;
            }

            primaryVector[0] = 1;
            primaryVector[1] = 0;
            primaryVector[2] = 0;

            for (int record = 0; record < recordCount; record++)
            {
                ApplyMatrixFilter(records, record, bestRecords[0], matrix);
                primaryVector[1] += bestRecords[0][1];
                primaryVector[2] += bestRecords[0][2];
            }

            primaryVector[1] /= recordCount;
            primaryVector[2] /= recordCount;
            MergeAndFinishRecord(primaryVector, bestRecords[0]);

            int clusterCount = 1;
            for (int split = 0; split < 3; split++)
            {
                splitVector[0] = 0;
                splitVector[1] = -1;
                splitVector[2] = 0;

                for (int cluster = 0; cluster < clusterCount; cluster++)
                {
                    for (int value = 0; value < ValuesPerRecord; value++)
                    {
                        bestRecords[clusterCount + cluster][value]
                            = 0.01 * splitVector[value] + bestRecords[cluster][value];
                    }
                }

                clusterCount = 1 << (split + 1);
                RefineRecordClusters(bestRecords, clusterCount, records, recordCount);
            }

            for (int predictor = 0; predictor < PredictorCount; predictor++)
            {
                coefficients[predictor * 2] = RoundCoefficient(-bestRecords[predictor][1] * 2048);
                coefficients[predictor * 2 + 1] = RoundCoefficient(-bestRecords[predictor][2] * 2048);
            }

            return coefficients;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static double[][] CreateMatrix(int rowCount)
        {
            double[][] matrix = new double[rowCount][];
            for (int row = 0; row < rowCount; row++)
            {
                matrix[row] = new double[3];
            }

            return matrix;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static short RoundCoefficient(double value)
        {
            if (value > short.MaxValue)
            {
                return short.MaxValue;
            }

            if (value < short.MinValue)
            {
                return short.MinValue;
            }

            return (short)Math.Round(value);
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void CalculateInnerProducts(double[] output, short[] pcmHistory)
        {
            for (int lag = 0; lag <= 2; lag++)
            {
                output[lag] = 0;
                for (int sample = 0; sample < 14; sample++)
                {
                    output[lag] -= pcmHistory[14 + sample - lag] * pcmHistory[14 + sample];
                }
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void CalculateOuterProducts(double[][] matrix, short[] pcmHistory)
        {
            for (int row = 1; row <= 2; row++)
            {
                for (int column = 1; column <= 2; column++)
                {
                    matrix[row][column] = 0;
                    for (int sample = 0; sample < 14; sample++)
                    {
                        matrix[row][column]
                            += pcmHistory[14 + sample - row] * pcmHistory[14 + sample - column];
                    }
                }
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static bool AnalyzeRanges(double[][] m, int[] idx, double[] reciprocal)
        {
            double value;
            double temporary;

            for (int row = 1; row <= 2; row++)
            {
                value = Math.Max(Math.Abs(m[row][1]), Math.Abs(m[row][2]));
                if (value < double.Epsilon)
                {
                    return true;
                }

                reciprocal[row] = 1 / value;
            }

            int maxIndex = 0;

            for (int column = 1; column <= 2; column++)
            {
                for (int row = 1; row < column; row++)
                {
                    temporary = m[row][column];
                    for (int previous = 1; previous < row; previous++)
                    {
                        temporary -= m[row][previous] * m[previous][column];
                    }

                    m[row][column] = temporary;
                }

                value = 0;
                for (int row = column; row <= 2; row++)
                {
                    temporary = m[row][column];
                    for (int previous = 1; previous < column; previous++)
                    {
                        temporary -= m[row][previous] * m[previous][column];
                    }

                    m[row][column] = temporary;
                    double scaledValue = Math.Abs(temporary) * reciprocal[row];
                    if (scaledValue >= value)
                    {
                        value = scaledValue;
                        maxIndex = row;
                    }
                }

                if (maxIndex != column)
                {
                    for (int index = 1; index <= 2; index++)
                    {
                        temporary = m[maxIndex][index];
                        m[maxIndex][index] = m[column][index];
                        m[column][index] = temporary;
                    }

                    reciprocal[maxIndex] = reciprocal[column];
                }

                idx[column] = maxIndex;
                if (column != 2)
                {
                    temporary = 1 / m[column][column];
                    for (int row = column + 1; row <= 2; row++)
                    {
                        m[row][column] *= temporary;
                    }
                }
            }

            double minimum = 1e10;
            double maximum = 0;
            for (int i = 1; i <= 2; i++)
            {
                temporary = Math.Abs(m[i][i]);
                minimum = Math.Min(minimum, temporary);
                maximum = Math.Max(maximum, temporary);
            }

            return minimum / maximum < 1e-10;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void ApplyBidirectionalFilter(double[][] matrix, int[] pivots, double[] output)
        {
            double temporary;
            int firstNonZero = 0;

            for (int row = 1; row <= 2; row++)
            {
                int pivot = pivots[row];
                temporary = output[pivot];
                output[pivot] = output[row];

                if (firstNonZero != 0)
                {
                    for (int column = firstNonZero; column < row; column++)
                    {
                        temporary -= output[column] * matrix[row][column];
                    }
                }
                else if (temporary != 0)
                {
                    firstNonZero = row;
                }

                output[row] = temporary;
            }

            for (int row = 2; row > 0; row--)
            {
                temporary = output[row];
                for (int column = row + 1; column <= 2; column++)
                {
                    temporary -= output[column] * matrix[row][column];
                }

                output[row] = temporary / matrix[row][row];
            }

            output[0] = 1;
        }
        //-------------------------------------------------------------------------------------------------------------------------------
        private static bool MergeQuadratic(double[] vector)
        {
            double secondOrder = vector[2];
            double denominator = 1 - secondOrder * secondOrder;

            if (denominator == 0)
            {
                return true;
            }

            vector[0] = (vector[0] - secondOrder * secondOrder) / denominator;
            vector[1] = (vector[1] - vector[1] * secondOrder) / denominator;
            return Math.Abs(vector[1]) > 1;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void FinishRecord(double[] input, double[,] output, int row)
        {
            LimitRecord(input);
            output[row, 0] = 1;
            output[row, 1] = input[2] * input[1] + input[1];
            output[row, 2] = input[2];
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void FinishRecord(double[] input, double[] output)
        {
            LimitRecord(input);
            output[0] = 1;
            output[1] = input[2] * input[1] + input[1];
            output[2] = input[2];
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void LimitRecord(double[] record)
        {
            const double Limit = 0.9999999999;

            for (int i = 1; i <= 2; i++)
            {
                if (record[i] >= 1)
                {
                    record[i] = Limit;
                }
                else if (record[i] <= -1)
                {
                    record[i] = -Limit;
                }
            }
        }
        //-------------------------------------------------------------------------------------------------------------------------------
        private static void ApplyMatrixFilter(double[,] source, int row, double[] destination, double[][] matrix)
        {
            matrix[2][0] = 1;
            for (int i = 1; i <= 2; i++)
            {
                matrix[2][i] = -source[row, i];
            }

            for (int i = 2; i > 0; i--)
            {
                double denominator = 1 - matrix[i][i] * matrix[i][i];
                for (int column = 1; column <= i; column++)
                {
                    matrix[i - 1][column]
                        = (matrix[i][i] * matrix[i][column] + matrix[i][column]) / denominator;
                }
            }

            destination[0] = 1;
            for (int i = 1; i <= 2; i++)
            {
                destination[i] = 0;
                for (int column = 1; column <= i; column++)
                {
                    destination[i] += matrix[i][column] * destination[i - column];
                }
            }
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void MergeAndFinishRecord(double[] source, double[] destination)
        {
            double[] temporary = new double[3];
            double scale = source[0];
            destination[0] = 1;

            for (int i = 1; i <= 2; i++)
            {
                double accumulated = 0;
                for (int previous = 1; previous < i; previous++)
                {
                    accumulated += destination[previous] * source[i - previous];
                }

                destination[i] = scale > 0 ? -(accumulated + source[i]) / scale : 0;
                temporary[i] = destination[i];

                for (int previous = 1; previous < i; previous++)
                {
                    destination[previous] += destination[i] * destination[i - previous];
                }

                scale *= 1 - destination[i] * destination[i];
            }

            FinishRecord(temporary, destination);
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static double CalculateContrast(double[] predictor, double[,] records, int row)
        {
            double recordValue = (records[row, 2] * records[row, 1] - records[row, 1])
                / (1 - records[row, 2] * records[row, 2]);
            double magnitude = predictor[0] * predictor[0]
                + predictor[1] * predictor[1]
                + predictor[2] * predictor[2];
            double adjacentProducts = predictor[0] * predictor[1]
                + predictor[1] * predictor[2];
            double outerProduct = predictor[0] * predictor[2];

            return magnitude
                + 2 * recordValue * adjacentProducts
                + 2 * (-records[row, 1] * recordValue - records[row, 2]) * outerProduct;
        }

        //-------------------------------------------------------------------------------------------------------------------------------
        private static void RefineRecordClusters(
            double[][] bestRecords,
            int clusterCount,
            double[,] records,
            int recordCount)
        {
            double[][] clusterSums = CreateMatrix(8);
            double[][] matrix = CreateMatrix(3);
            int[] recordsPerCluster = new int[8];
            double[] filteredRecord = new double[3];

            for (int pass = 0; pass < 2; pass++)
            {
                for (int cluster = 0; cluster < clusterCount; cluster++)
                {
                    recordsPerCluster[cluster] = 0;
                    Array.Clear(clusterSums[cluster], 0, 3);
                }

                for (int record = 0; record < recordCount; record++)
                {
                    int closestCluster = 0;
                    double smallestContrast = 1e30;

                    for (int cluster = 0; cluster < clusterCount; cluster++)
                    {
                        double contrast = CalculateContrast(bestRecords[cluster], records, record);
                        if (contrast < smallestContrast)
                        {
                            smallestContrast = contrast;
                            closestCluster = cluster;
                        }
                    }

                    recordsPerCluster[closestCluster]++;
                    ApplyMatrixFilter(records, record, filteredRecord, matrix);

                    for (int value = 0; value <= 2; value++)
                    {
                        clusterSums[closestCluster][value] += filteredRecord[value];
                    }
                }

                for (int cluster = 0; cluster < clusterCount; cluster++)
                {
                    if (recordsPerCluster[cluster] > 0)
                    {
                        for (int value = 0; value <= 2; value++)
                        {
                            clusterSums[cluster][value] /= recordsPerCluster[cluster];
                        }
                    }

                    MergeAndFinishRecord(clusterSums[cluster], bestRecords[cluster]);
                }
            }
        }
    }
}

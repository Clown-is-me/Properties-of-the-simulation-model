using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace FoodStoreSimulation
{
    // ====================================================
    // Класс 1: StatisticalAnalyzer - для запуска экспериментов
    // ====================================================
    public static class StatisticalAnalyzer
    {
        // Метод для запуска N повторных прогонов и сбора данных по откликам
        public static (List<double> systemTimes, List<double> checkoutUtils) RunMultipleReplications(
            SimulatorConfig cfg, int replications, double simulationDuration)
        {
            var systemTimes = new List<double>();
            var checkoutUtils = new List<double>();
            
            for (int i = 0; i < replications; i++)
            {
                var cfgCopy = JsonSerializer.Deserialize<SimulatorConfig>(JsonSerializer.Serialize(cfg));
                cfgCopy!.RandomSeed = cfg.RandomSeed + i;
                cfgCopy.SimulationDuration = simulationDuration;
                
                var sim = new FoodStoreSimulator(cfgCopy, trace: false);
                sim.Run();
                var result = sim.GetResult();
                
                systemTimes.Add(result.AverageSystemTime);
                checkoutUtils.Add(result.CheckoutUtilizations.Average());
            }
            
            return (systemTimes, checkoutUtils);
        }
        
        // Метод для запуска одного длинного прогона с детальными данными
        public static SimulationResult RunSingleLongRun(SimulatorConfig cfg, double duration, bool trace = false)
        {
            var cfgCopy = JsonSerializer.Deserialize<SimulatorConfig>(JsonSerializer.Serialize(cfg));
            cfgCopy!.SimulationDuration = duration;
            
            var sim = new FoodStoreSimulator(cfgCopy, trace);
            sim.Run();
            return sim.GetResult();
        }
        
        // Метод для оценки чувствительности (для задачи 6)
        public static List<SensitivityResult> RunSensitivityAnalysis(
            SimulatorConfig baseCfg, 
            string parameterName, 
            List<double> parameterValues, 
            double duration, 
            int replications = 3)
        {
            var results = new List<SensitivityResult>();
            
            foreach (double value in parameterValues)
            {
                var cfg = JsonSerializer.Deserialize<SimulatorConfig>(JsonSerializer.Serialize(baseCfg));
                
                // Устанавливаем значение параметра с защитой от ошибок
                switch (parameterName)
                {
                    case "CheckoutCount":
                        cfg!.CheckoutCount = Math.Max(1, (int)value);
                        break;
                    case "DepartmentCount":
                        cfg!.DepartmentCount = Math.Clamp((int)value, 1, 4); // Максимум 4 отдела
                        break;
                    case "MeanInterArrivalTime":
                        cfg!.MeanInterArrivalTime = Math.Max(0.5, value);
                        break;
                    case "CheckoutTimeMax":
                        cfg!.CheckoutTimeMax = Math.Max(0.5, value);
                        break;
                    case "DepartmentServiceMax":
                        cfg!.DepartmentServiceMax = Math.Max(0.5, value);
                        break;
                }
                
                // Запускаем несколько репликаций для надежности
                var (sysTimes, utils) = RunMultipleReplications(cfg!, replications, duration);
                
                results.Add(new SensitivityResult
                {
                    Parameter = parameterName,
                    Value = value,
                    MeanSystemTime = sysTimes.Average(),
                    StdSystemTime = StatisticsCalculator.StdDev(sysTimes),
                    MeanUtilization = utils.Average(),
                    StdUtilization = StatisticsCalculator.StdDev(utils)
                });
            }
            
            return results;
        }
    }
    
    // ====================================================
    // Класс 2: StatisticsCalculator - статистические вычисления
    // ====================================================
    public static class StatisticsCalculator
    {
        // Основные статистики
        public static double Mean(IEnumerable<double> values) => values.Average();
        
        public static double StdDev(IEnumerable<double> values)
        {
            var list = values.ToList();
            if (list.Count < 2) return 0.0;
            var mean = list.Average();
            return Math.Sqrt(list.Sum(v => Math.Pow(v - mean, 2)) / (list.Count - 1));
        }
        
        // Доверительный интервал (t-распределение)
        public static (double lower, double upper, double margin) ConfidenceInterval(
            IEnumerable<double> values, double confidenceLevel = 0.95)
        {
            var list = values.ToList();
            if (list.Count == 0) return (0, 0, 0);
            
            double mean = Mean(list);
            double stdDev = StdDev(list);
            double stdErr = stdDev / Math.Sqrt(list.Count);
            
            // Квантиль t-распределения
            double tValue = GetTValue(list.Count - 1, confidenceLevel);
            
            double margin = tValue * stdErr;
            return (mean - margin, mean + margin, margin);
        }
        
        private static double GetTValue(int df, double confidenceLevel)
        {
            // Таблица t-значений для 95% доверительного уровня
            var tTable = new Dictionary<int, double>
            {
                {1, 12.706}, {2, 4.303}, {3, 3.182}, {4, 2.776}, {5, 2.571},
                {6, 2.447}, {7, 2.365}, {8, 2.306}, {9, 2.262}, {10, 2.228},
                {11, 2.201}, {12, 2.179}, {13, 2.160}, {14, 2.145}, {15, 2.131},
                {16, 2.120}, {17, 2.110}, {18, 2.101}, {19, 2.093}, {20, 2.086},
                {25, 2.060}, {30, 2.042}, {40, 2.021}, {60, 2.000}, {120, 1.980}
            };
            
            if (tTable.ContainsKey(df)) return tTable[df];
            
            // Для больших степеней свободы используем нормальное распределение
            return confidenceLevel switch
            {
                0.90 => 1.645,
                0.95 => 1.960,
                0.99 => 2.576,
                _ => 1.960
            };
        }
        
        // Критерий хи-квадрат для нормальности (упрощенная версия)
        public static (double chi2, int df, double pValue, bool isNormal) ChiSquareNormalityTest(
            List<double> data, int bins = 10, double alpha = 0.05)
        {
            if (data.Count < 20)
            {
                bins = Math.Min(bins, 5); // Меньше интервалов для малых выборок
            }
            
            double mean = Mean(data);
            double stdDev = StdDev(data);
            int n = data.Count;
            
            // Минимум 5 наблюдений в каждом интервале
            bins = Math.Min(bins, n / 5);
            if (bins < 3) return (0, 0, 1.0, true);
            
            // Границы интервалов на основе теоретического нормального распределения
            double[] boundaries = new double[bins - 1];
            for (int i = 1; i < bins; i++)
            {
                double p = (double)i / bins;
                boundaries[i - 1] = mean + stdDev * NormalQuantile(p);
            }
            
            // Наблюдаемые частоты
            int[] observed = new int[bins];
            foreach (double value in data)
            {
                int bin = 0;
                while (bin < bins - 1 && value > boundaries[bin])
                    bin++;
                observed[bin]++;
            }
            
            // Ожидаемые частоты
            double[] expected = new double[bins];
            double expectedPerBin = n / (double)bins;
            for (int i = 0; i < bins; i++)
                expected[i] = expectedPerBin;
            
            // Вычисляем хи-квадрат
            double chi2 = 0;
            for (int i = 0; i < bins; i++)
            {
                if (expected[i] > 1) // Избегаем деления на 0 или очень маленькие числа
                    chi2 += Math.Pow(observed[i] - expected[i], 2) / expected[i];
            }
            
            int degreesOfFreedom = bins - 3; // -1 для суммы, -2 для параметров нормального распределения
            if (degreesOfFreedom < 1) degreesOfFreedom = 1;
            
            double pValue = ChiSquarePValue(chi2, degreesOfFreedom);
            bool isNormal = pValue > alpha;
            
            return (chi2, degreesOfFreedom, pValue, isNormal);
        }
        
        private static double NormalQuantile(double p)
        {
            // Простая аппроксимация обратной функции нормального распределения
            if (p <= 0 || p >= 1) return 0;
            
            const double a1 = -39.6968302866538; const double a2 = 220.946098424521;
            const double a3 = -275.928510446969; const double a4 = 138.357751867269;
            const double a5 = -30.6647980661472; const double a6 = 2.50662827745924;
            
            const double b1 = -54.4760987982241; const double b2 = 161.585836858041;
            const double b3 = -155.698979859887; const double b4 = 66.8013118877197;
            const double b5 = -13.2806815528857;
            
            const double c1 = -7.78489400243029E-03; const double c2 = -0.322396458041136;
            const double c3 = -2.40075827716184; const double c4 = -2.54973253934373;
            const double c5 = 4.37466414146497; const double c6 = 2.93816398269878;
            
            const double d1 = 7.78469570904146E-03; const double d2 = 0.32246712907004;
            const double d3 = 2.445134137143; const double d4 = 3.75440866190742;
            
            const double p_low = 0.02425;
            const double p_high = 1 - p_low;
            
            double q, r;
            
            if (p < p_low)
            {
                q = Math.Sqrt(-2 * Math.Log(p));
                return (((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
                       ((((d1 * q + d2) * q + d3) * q + d4) * q + 1);
            }
            else if (p <= p_high)
            {
                q = p - 0.5;
                r = q * q;
                return (((((a1 * r + a2) * r + a3) * r + a4) * r + a5) * r + a6) * q /
                       (((((b1 * r + b2) * r + b3) * r + b4) * r + b5) * r + 1);
            }
            else
            {
                q = Math.Sqrt(-2 * Math.Log(1 - p));
                return -(((((c1 * q + c2) * q + c3) * q + c4) * q + c5) * q + c6) /
                       ((((d1 * q + d2) * q + d3) * q + d4) * q + 1);
            }
        }
        
        private static double ChiSquarePValue(double chi2, int df)
        {
            // Аппроксимация p-value для распределения хи-квадрат
            if (df <= 0 || chi2 < 0) return 1.0;
            
            // Используем аппроксимацию через гамма-функцию
            double x = chi2 / 2.0;
            double sum = Math.Exp(-x);
            double term = sum;
            
            for (int k = 1; k <= df / 2; k++)
            {
                term *= x / k;
                sum += term;
            }
            
            return Math.Min(1.0, Math.Max(0.0, 1.0 - sum));
        }
        
        // Автокорреляция (для задачи 5)
        public static double Autocorrelation(List<double> data, int lag)
        {
            if (lag <= 0 || lag >= data.Count - 1) return 0;
            
            double mean = Mean(data);
            int n = data.Count;
            
            double numerator = 0;
            double denominator = 0;
            
            for (int i = 0; i < n - lag; i++)
            {
                numerator += (data[i] - mean) * (data[i + lag] - mean);
                denominator += Math.Pow(data[i] - mean, 2);
            }
            
            // Нормализуем по всем точкам
            if (denominator > 0)
                return numerator / denominator;
            
            return 0;
        }
        
        // Относительная погрешность
        public static double RelativeError(double margin, double mean) => 
            mean != 0 ? Math.Abs(margin / mean) * 100 : 0;
    }
    
    // ====================================================
    // Вспомогательные классы для результатов
    // ====================================================
    public class SensitivityResult
    {
        public string Parameter { get; set; } = "";
        public double Value { get; set; }
        public double MeanSystemTime { get; set; }
        public double StdSystemTime { get; set; }
        public double MeanUtilization { get; set; }
        public double StdUtilization { get; set; }
    }
    
    public class AccuracyResult
    {
        public int Replications { get; set; }
        public double SystemTimeError { get; set; }
        public double UtilizationError { get; set; }
    }
    
    public class TransientSegment
    {
        public int SegmentNumber { get; set; }
        public double StartTime { get; set; }
        public double EndTime { get; set; }
        public double MeanTime { get; set; }
        public double StdDev { get; set; }
    }
    
    public class ContinuousRunComparison
    {
        public List<double>? SystemTimesShort { get; set; } // 15 прогонов
        public double LongRunSystemTime { get; set; } // Один длинный прогон
        public List<double>? CheckoutUtilsShort { get; set; }
        public double LongRunCheckoutUtil { get; set; }
        public double ShortRunMeanSystemTime { get; set; }
        public double ShortRunStdSystemTime { get; set; }
        public double ShortRunMeanUtilization { get; set; }
        public double ShortRunStdUtilization { get; set; }
        public double SystemTimeDifferencePercent { get; set; }
        public double UtilizationDifferencePercent { get; set; }
        public bool IsContinuousFeasible { get; set; }
        public string Recommendation { get; set; } = "";
    }

    // ====================================================
    // Класс для хранения всех результатов ЛР2
    // ====================================================
    public class Lab2Results
    {
        public ContinuousRunComparison? ContinuousComparison { get; set; }
        public DateTime AnalysisTime { get; set; } = DateTime.Now;
        public SimulatorConfig Config { get; set; } = new();
        
        // Результаты задачи 1
        public List<double>? SystemTimesForNormality { get; set; }
        public List<double>? CheckoutUtilsForNormality { get; set; }
        public (double chi2, int df, double pValue, bool isNormal, double mean, double std) SystemTimeStats { get; set; }
        public (double chi2, int df, double pValue, bool isNormal, double mean, double std) UtilizationStats { get; set; }
        
        // Результаты задачи 2
        public List<double>? SystemTimesForCI { get; set; }
        public List<double>? CheckoutUtilsForCI { get; set; }
        public (double lower, double upper, double margin, double mean) SystemTimeCI { get; set; }
        public (double lower, double upper, double margin, double mean) UtilizationCI { get; set; }
        
        // Результаты задачи 3
        public List<AccuracyResult>? AccuracyResults { get; set; }
        
        // Результаты задачи 4
        public List<TransientSegment>? TransientResults { get; set; }
        
        // Результаты задачи 5
        public double[]? Autocorrelations { get; set; }
        public bool CanUseContinuous { get; set; }
        
        // Результаты задачи 6
        public List<SensitivityResult>? SensitivityResults { get; set; }
        public string? MostSensitiveParam { get; set; }
        public double SensitivityRange { get; set; }
    }
    
    // ====================================================
    // Главный класс для выполнения всех задач ЛР2
    // ====================================================
    public class Lab2Analysis
    {
        private readonly SimulatorConfig _baseConfig;
        
        public Lab2Analysis(SimulatorConfig? config = null)
        {
            _baseConfig = config ?? new SimulatorConfig();
        }
        
        // ЗАДАЧА 1: Проверка нормальности распределения откликов
        public (List<double> systemTimes, List<double> checkoutUtils) Task1_NormalityTest(
            int longRunReplications = 1000, double duration = 800)
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine("ЗАДАЧА 1: Проверка гипотезы о нормальности распределения откликов");
            Console.WriteLine(new string('=', 70));
    
            var (systemTimes, checkoutUtils) = StatisticalAnalyzer.RunMultipleReplications(
                _baseConfig, longRunReplications, duration);
    
            Console.WriteLine($"\nДанные: {longRunReplications} длинных прогонов по {duration} минут");
    
            // Улучшенная проверка нормальности с объединением бинов
            Console.WriteLine("\n1. СРЕДНЕЕ ВРЕМЯ В СИСТЕМЕ:");
            var (chi2sys, dfsys, pSys, isNormalSys, binsSys) = ImprovedChiSquareNormalityTest(systemTimes, 15);
            Console.WriteLine($"   Хи-квадрат = {chi2sys:F4}, df = {dfsys}, p-value = {pSys:F4}");
            Console.WriteLine($"   Использовано бинов: {binsSys} (объединено при частоте < 5)");
            Console.WriteLine($"   Гипотеза о нормальности: {(isNormalSys ? "ПРИНИМАЕТСЯ (p > 0.05)" : "ОТВЕРГАЕТСЯ (p ≤ 0.05)")}");
            Console.WriteLine($"   Среднее = {systemTimes.Average():F2}, Ст.откл = {StatisticsCalculator.StdDev(systemTimes):F2}");
    
            Console.WriteLine("\n2. СРЕДНЯЯ ЗАГРУЗКА КАСС:");
            var (chi2util, dfutil, pUtil, isNormalUtil, binsUtil) = ImprovedChiSquareNormalityTest(checkoutUtils, 15);
            Console.WriteLine($"   Хи-квадрат = {chi2util:F4}, df = {dfutil}, p-value = {pUtil:F4}");
            Console.WriteLine($"   Использовано бинов: {binsUtil} (объединено при частоте < 5)");
            Console.WriteLine($"   Гипотеза о нормальности: {(isNormalUtil ? "ПРИНИМАЕТСЯ (p > 0.05)" : "ОТВЕРГАЕТСЯ (p ≤ 0.05)")}");
            Console.WriteLine($"   Среднее = {checkoutUtils.Average():P1}, Ст.откл = {StatisticsCalculator.StdDev(checkoutUtils):P3}");
    
            return (systemTimes, checkoutUtils);
        }
        
        private (double chi2, int df, double pValue, bool isNormal, int finalBins) ImprovedChiSquareNormalityTest(
    List<double> data, int initialBins = 15, double alpha = 0.05)
        {
            if (data == null || data.Count < 30)
            {
                return (0, 0, 1.0, true, 0);
            }
            
            int n = data.Count;
            double mean = StatisticsCalculator.Mean(data);
            double stdDev = StatisticsCalculator.StdDev(data);
            
            // Шаг 1: Определяем начальные границы бинов
            double min = data.Min();
            double max = data.Max();
            double range = max - min;
            
            if (range == 0) return (0, 0, 1.0, true, 1);
            
            // Шаг 2: Создаем начальные бины
            double binWidth = range / initialBins;
            List<double> boundaries = new List<double>();
            for (int i = 1; i < initialBins; i++)
            {
                boundaries.Add(min + i * binWidth);
            }
            
            // Шаг 3: Распределяем данные по бинам
            int[] observed = new int[initialBins];
            foreach (double value in data)
            {
                int bin = 0;
                while (bin < initialBins - 1 && value > boundaries[bin])
                    bin++;
                observed[bin]++;
            }
            
            // Шаг 4: Объединяем бины с частотой < 5
            List<int> mergedObserved = new List<int>();
            int currentSum = 0;
            
            for (int i = 0; i < observed.Length; i++)
            {
                currentSum += observed[i];
                
                // Объединяем, если частота < 5 и не последний бин
                if (currentSum >= 5 || i == observed.Length - 1)
                {
                    mergedObserved.Add(currentSum);
                    currentSum = 0;
                }
                // Если последний бин с частотой < 5, объединяем с предыдущим
                else if (i == observed.Length - 1 && currentSum < 5 && mergedObserved.Count > 0)
                {
                    mergedObserved[mergedObserved.Count - 1] += currentSum;
                }
            }
            
            int finalBins = mergedObserved.Count;
            
            // Шаг 5: Проверяем, что осталось минимум 3 бина после объединения
            if (finalBins < 3)
            {
                return (0, 0, 1.0, true, finalBins);
            }
            
            // Шаг 6: Вычисляем ожидаемые частоты для объединенных бинов
            // Для этого нам нужны границы объединенных бинов
            double[] expected = new double[finalBins];
            double expectedPerBin = n / (double)finalBins;
            
            for (int i = 0; i < finalBins; i++)
            {
                expected[i] = expectedPerBin;
            }
            
            // Шаг 7: Вычисляем хи-квадрат
            double chi2 = 0;
            for (int i = 0; i < finalBins; i++)
            {
                if (expected[i] > 0)
                {
                    chi2 += Math.Pow(mergedObserved[i] - expected[i], 2) / expected[i];
                }
            }
            
            // Шаг 8: Степени свободы = бины - 1 - параметры нормального распределения (2)
            int degreesOfFreedom = finalBins - 3;
            if (degreesOfFreedom < 1) degreesOfFreedom = 1;
            
            // Шаг 9: Вычисляем p-value
            double pValue = ChiSquarePValue(chi2, degreesOfFreedom);
            bool isNormal = pValue > alpha;
            
            return (chi2, degreesOfFreedom, pValue, isNormal, finalBins);
        }

        // Вспомогательный метод для вычисления p-value (должен быть в StatisticsCalculator)
        private static double ChiSquarePValue(double chi2, int df)
        {
            if (df <= 0 || chi2 < 0) return 1.0;
            
            // Аппроксимация через неполную гамма-функцию
            double x = chi2 / 2.0;
            double sum = Math.Exp(-x);
            double term = sum;
            
            for (int k = 1; k <= df / 2; k++)
            {
                term *= x / k;
                sum += term;
            }
            
            return Math.Min(1.0, Math.Max(0.0, 1.0 - sum));
        }
        
        // ЗАДАЧА 2: Точечные и интервальные оценки
        public (List<double> systemTimes, List<double> checkoutUtils) Task2_PointIntervalEstimates(
            int replications = 20, double alpha = 0.05)
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine($"ЗАДАЧА 2: Точечные и интервальные оценки ({replications} прогонов, α={alpha})");
            Console.WriteLine(new string('=', 70));
            
            var (systemTimes, checkoutUtils) = StatisticalAnalyzer.RunMultipleReplications(
                _baseConfig, replications, _baseConfig.SimulationDuration);
            
            Console.WriteLine($"\nОтклик 1: СРЕДНЕЕ ВРЕМЯ В СИСТЕМЕ");
            double meanSys = StatisticsCalculator.Mean(systemTimes);
            double stdSys = StatisticsCalculator.StdDev(systemTimes);
            var (lowerSys, upperSys, marginSys) = StatisticsCalculator.ConfidenceInterval(systemTimes, 1 - alpha);
            
            Console.WriteLine($"   Точечная оценка: {meanSys:F2} мин.");
            Console.WriteLine($"   Стандартное отклонение: {stdSys:F2}");
            Console.WriteLine($"   Стандартная ошибка: {stdSys / Math.Sqrt(replications):F2}");
            Console.WriteLine($"   {100 * (1 - alpha)}% ДИ: [{lowerSys:F2}, {upperSys:F2}]");
            Console.WriteLine($"   Полуширина ДИ: {marginSys:F2} мин.");
            Console.WriteLine($"   Относительная погрешность: {StatisticsCalculator.RelativeError(marginSys, meanSys):F1}%");
            
            Console.WriteLine($"\nОтклик 2: СРЕДНЯЯ ЗАГРУЗКА КАСС");
            double meanUtil = StatisticsCalculator.Mean(checkoutUtils);
            double stdUtil = StatisticsCalculator.StdDev(checkoutUtils);
            var (lowerUtil, upperUtil, marginUtil) = StatisticsCalculator.ConfidenceInterval(checkoutUtils, 1 - alpha);
            
            Console.WriteLine($"   Точечная оценка: {meanUtil:P1}");
            Console.WriteLine($"   Стандартное отклонение: {stdUtil:P3}");
            Console.WriteLine($"   Стандартная ошибка: {stdUtil / Math.Sqrt(replications):P3}");
            Console.WriteLine($"   {100 * (1 - alpha)}% ДИ: [{lowerUtil:P1}, {upperUtil:P1}]");
            Console.WriteLine($"   Полуширина ДИ: {marginUtil:P3}");
            Console.WriteLine($"   Относительная погрешность: {StatisticsCalculator.RelativeError(marginUtil, meanUtil):F1}%");
            
            return (systemTimes, checkoutUtils);
        }
        
        // ЗАДАЧА 3: Зависимость точности от количества прогонов
        public List<AccuracyResult> Task3_AccuracyVsReplications(int[] replicationCounts = null)
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine("ЗАДАЧА 3: Зависимость точности от количества прогонов");
            Console.WriteLine(new string('=', 70));
            
            replicationCounts ??= new[] { 5, 10, 15, 20, 30, 40, 50, 75, 100 };
            var results = new List<AccuracyResult>();
            
            Console.WriteLine("\nКол-во прогонов | Погрешность времени | Погрешность загрузки");
            Console.WriteLine(new string('-', 60));
            
            foreach (int n in replicationCounts)
            {
                var (systemTimes, checkoutUtils) = StatisticalAnalyzer.RunMultipleReplications(
                    _baseConfig, n, _baseConfig.SimulationDuration);
                
                var (_, _, marginSys) = StatisticsCalculator.ConfidenceInterval(systemTimes);
                var (_, _, marginUtil) = StatisticsCalculator.ConfidenceInterval(checkoutUtils);
                
                double meanSys = systemTimes.Average();
                double meanUtil = checkoutUtils.Average();
                
                double sysError = StatisticsCalculator.RelativeError(marginSys, meanSys);
                double utilError = StatisticsCalculator.RelativeError(marginUtil, meanUtil);
                
                results.Add(new AccuracyResult 
                { 
                    Replications = n, 
                    SystemTimeError = sysError, 
                    UtilizationError = utilError 
                });
                
                Console.WriteLine($"{n,13} | {sysError,18:F1}% | {utilError,17:F1}%");
            }
            
            // Определяем, при каком N достигается 5% погрешность
            var sys5Percent = results.FirstOrDefault(r => r.SystemTimeError <= 5.0);
            var util5Percent = results.FirstOrDefault(r => r.UtilizationError <= 5.0);
            
            Console.WriteLine($"\nВЫВОДЫ:");
            Console.WriteLine($"- Для времени в системе 5% точность достигается при N ≥ {(sys5Percent?.Replications.ToString() ?? ">100")}");
            Console.WriteLine($"- Для загрузки касс 5% точность достигается при N ≥ {(util5Percent?.Replications.ToString() ?? ">100")}");
            
            // Рекомендация
            int recommendedN = Math.Max(
                sys5Percent?.Replications ?? 100,
                util5Percent?.Replications ?? 100);
            
            Console.WriteLine($"- Рекомендуемое количество прогонов: {recommendedN}");
            
            return results;
        }
        
        // ЗАДАЧА 4: Анализ переходного периода
        public List<TransientSegment> Task4_TransientPeriodAnalysis(double longDuration = 1000)
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine("ЗАДАЧА 4: Анализ переходного периода");
            Console.WriteLine(new string('=', 70));
            
            var result = StatisticalAnalyzer.RunSingleLongRun(_baseConfig, longDuration);
            var systemTimes = result.PerCustomerSystemTime;
            
            var segments = new List<TransientSegment>();
            
            if (systemTimes.Count > 0)
            {
                int segmentCount = 10;
                double maxTime = systemTimes.Max(p => p.Time);
                double segmentLength = maxTime / segmentCount;
                
                for (int i = 0; i < segmentCount; i++)
                {
                    double start = i * segmentLength;
                    double end = (i + 1) * segmentLength;
                    
                    var timesInSegment = systemTimes
                        .Where(p => p.Time >= start && p.Time < end)
                        .Select(p => p.Value)
                        .ToList();
                    
                    if (timesInSegment.Count > 5)
                    {
                        segments.Add(new TransientSegment
                        {
                            SegmentNumber = i + 1,
                            StartTime = start,
                            EndTime = end,
                            MeanTime = timesInSegment.Average(),
                            StdDev = StatisticsCalculator.StdDev(timesInSegment)
                        });
                    }
                }
                
                Console.WriteLine("\nСтатистика по временным сегментам:");
                Console.WriteLine("Сегмент | Время начала | Время конца | Среднее время | Ст.откл");
                Console.WriteLine(new string('-', 70));
                
                foreach (var segment in segments)
                {
                    Console.WriteLine($"{segment.SegmentNumber,7} | {segment.StartTime,12:F0} | {segment.EndTime,11:F0} | {segment.MeanTime,13:F2} | {segment.StdDev,8:F2}");
                }
                
                // Определяем переходный период
                if (segments.Count >= 4)
                {
                    var steadyState = segments.Last();
                    double steadyMean = steadyState.MeanTime;
                    double threshold = 0.1 * steadyMean;
                    
                    int transientEnd = 0;
                    for (int i = 0; i < segments.Count - 1; i++)
                    {
                        if (Math.Abs(segments[i].MeanTime - steadyMean) < threshold)
                        {
                            transientEnd = i;
                            break;
                        }
                    }
                    
                    if (transientEnd > 0)
                    {
                        double transientDuration = segments[transientEnd].StartTime;
                        Console.WriteLine($"\nВЫВОДЫ:");
                        Console.WriteLine($"- Переходный период: {transientDuration:F0} минут");
                        Console.WriteLine($"- Рекомендуется исключить первые {transientDuration:F0} минут из анализа");
                    }
                }
            }
            
            return segments;
        }
        
        // ЗАДАЧА 5: Проверка возможности непрерывного прогона
        public ContinuousRunComparison Task5_ContinuousRunComparison(double longDuration = 5000)
    {
        Console.WriteLine("\n" + new string('=', 70));
        Console.WriteLine("ЗАДАЧА 5: Сравнение 15 прогонов и одного длинного прогона");
        Console.WriteLine(new string('=', 70));
        
        // 1. Запускаем 15 коротких прогонов (как в задаче 3)
        Console.WriteLine("\n1. Запуск 15 коротких прогонов:");
        var (systemTimesShort, checkoutUtilsShort) = StatisticalAnalyzer.RunMultipleReplications(
            _baseConfig, 15, _baseConfig.SimulationDuration);
        
        double shortMeanSys = StatisticsCalculator.Mean(systemTimesShort);
        double shortStdSys = StatisticsCalculator.StdDev(systemTimesShort);
        double shortMeanUtil = StatisticsCalculator.Mean(checkoutUtilsShort);
        double shortStdUtil = StatisticsCalculator.StdDev(checkoutUtilsShort);
        
        Console.WriteLine($"   • Среднее время: {shortMeanSys:F2} ± {shortStdSys:F2} мин");
        Console.WriteLine($"   • Средняя загрузка: {shortMeanUtil:P1} ± {shortStdUtil:P3}");
        
        // 2. Запускаем один очень длинный прогон
        Console.WriteLine("\n2. Запуск одного длинного прогона:");
        var longRunResult = StatisticalAnalyzer.RunSingleLongRun(_baseConfig, longDuration);
        double longMeanSys = longRunResult.AverageSystemTime;
        double longMeanUtil = longRunResult.CheckoutUtilizations.Average();
        
        Console.WriteLine($"   • Время (длинный прогон): {longMeanSys:F2} мин");
        Console.WriteLine($"   • Загрузка (длинный прогон): {longMeanUtil:P1}");
        
        // 3. Сравниваем результаты
        double sysDiffPercent = Math.Abs((shortMeanSys - longMeanSys) / longMeanSys * 100);
        double utilDiffPercent = Math.Abs((shortMeanUtil - longMeanUtil) / longMeanUtil * 100);
        
        Console.WriteLine("\n3. Сравнение результатов:");
        Console.WriteLine($"   • Разница по времени: {sysDiffPercent:F1}%");
        Console.WriteLine($"   • Разница по загрузке: {utilDiffPercent:F1}%");
        
        // 4. Определяем возможность непрерывного прогона
        bool isContinuousFeasible = sysDiffPercent <= 5.0 && utilDiffPercent <= 5.0;
        string recommendation = isContinuousFeasible 
            ? "Можно использовать непрерывный прогон - разница < 5%" 
            : "Не рекомендуется непрерывный прогон - разница > 5%";
        
        Console.WriteLine($"\n4. Вывод: {(isContinuousFeasible ? "МОЖНО" : "НЕЛЬЗЯ")} использовать непрерывный прогон");
        Console.WriteLine($"   Основание: {recommendation}");
        
        return new ContinuousRunComparison
        {
            SystemTimesShort = systemTimesShort,
            LongRunSystemTime = longMeanSys,
            CheckoutUtilsShort = checkoutUtilsShort,
            LongRunCheckoutUtil = longMeanUtil,
            ShortRunMeanSystemTime = shortMeanSys,
            ShortRunStdSystemTime = shortStdSys,
            ShortRunMeanUtilization = shortMeanUtil,
            ShortRunStdUtilization = shortStdUtil,
            SystemTimeDifferencePercent = sysDiffPercent,
            UtilizationDifferencePercent = utilDiffPercent,
            IsContinuousFeasible = isContinuousFeasible,
            Recommendation = recommendation
        };
    }
        
        // ЗАДАЧА 6: Оценка чувствительности
        public (List<SensitivityResult> results, string mostSensitive, double range) Task6_SensitivityAnalysis()
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine("ЗАДАЧА 6: Оценка чувствительности откликов к вариациям переменных");
            Console.WriteLine(new string('=', 70));
            
            var parametersToTest = new Dictionary<string, List<double>>
            {
                { "CheckoutCount", new List<double> { 1, 2, 3, 4, 5 } },
                { "MeanInterArrivalTime", new List<double> { 3.0, 4.0, 5.0, 6.0, 7.0 } },
                { "CheckoutTimeMax", new List<double> { 2.0, 3.0, 4.0, 5.0, 6.0 } },
                { "DepartmentCount", new List<double> { 1, 2, 3, 4 } }
            };
            
            var allResults = new List<SensitivityResult>();
            
            foreach (var param in parametersToTest)
            {
                Console.WriteLine($"\nАнализ чувствительности к параметру: {param.Key}");
                Console.WriteLine(new string('-', 50));
                
                var results = StatisticalAnalyzer.RunSensitivityAnalysis(
                    _baseConfig, param.Key, param.Value, _baseConfig.SimulationDuration, 3);
                
                allResults.AddRange(results);
                
                foreach (var res in results)
                {
                    Console.WriteLine($"{param.Key} = {res.Value}: " +
                                    $"Время = {res.MeanSystemTime:F2} ± {res.StdSystemTime:F2}");
                }
            }
            
            // Находим наиболее чувствительный параметр
            string mostSensitive = "";
            double maxRange = 0;
            
            var paramGroups = allResults.GroupBy(r => r.Parameter);
            foreach (var group in paramGroups)
            {
                double range = group.Max(r => r.MeanSystemTime) - group.Min(r => r.MeanSystemTime);
                if (range > maxRange)
                {
                    maxRange = range;
                    mostSensitive = group.Key;
                }
            }
            
            Console.WriteLine($"\nНаиболее чувствительный параметр: {mostSensitive}");
            Console.WriteLine($"Диапазон изменения времени: {maxRange:F2} мин");
            
            return (allResults, mostSensitive, maxRange);
        }
        
        // Главный метод для выполнения всех задач
        public Lab2Results RunAllTasks()
        {
            Console.WriteLine("=== ЛАБОРАТОРНАЯ РАБОТА 3: СТАТИСТИЧЕСКИЙ АНАЛИЗ ИМИТАЦИОННОЙ МОДЕЛИ ===");
            Console.WriteLine($"Конфигурация: Длительность={_baseConfig.SimulationDuration} мин, " +
                            $"Касс={_baseConfig.CheckoutCount}, Отделов={_baseConfig.DepartmentCount}");
            Console.WriteLine(new string('=', 70));
            
            var results = new Lab2Results
            {
                Config = _baseConfig
            };
            
            // Задача 1
            var (sysTimesNorm, checkoutUtilsNorm) = Task1_NormalityTest(1000, 800);
            results.SystemTimesForNormality = sysTimesNorm;
            results.CheckoutUtilsForNormality = checkoutUtilsNorm;
    
            // Вызываем улучшенный тест для получения статистик
            var (chi2sys, dfsys, pSys, isNormalSys, binsSys) = ImprovedChiSquareNormalityTest(sysTimesNorm);
            results.SystemTimeStats = (chi2sys, dfsys, pSys, isNormalSys, 
                sysTimesNorm.Average(), StatisticsCalculator.StdDev(sysTimesNorm));
    
            var (chi2util, dfutil, pUtil, isNormalUtil, binsUtil) = ImprovedChiSquareNormalityTest(checkoutUtilsNorm);
            results.UtilizationStats = (chi2util, dfutil, pUtil, isNormalUtil,
                checkoutUtilsNorm.Average(), StatisticsCalculator.StdDev(checkoutUtilsNorm));
            
            
            // Задача 2
            var (sysTimesCI, checkoutUtilsCI) = Task2_PointIntervalEstimates(20, 0.05);
            results.SystemTimesForCI = sysTimesCI;
            results.CheckoutUtilsForCI = checkoutUtilsCI;
            var (lowerSys, upperSys, marginSys) = StatisticsCalculator.ConfidenceInterval(sysTimesCI);
            results.SystemTimeCI = (lowerSys, upperSys, marginSys, sysTimesCI.Average());
            var (lowerUtil, upperUtil, marginUtil) = StatisticsCalculator.ConfidenceInterval(checkoutUtilsCI);
            results.UtilizationCI = (lowerUtil, upperUtil, marginUtil, checkoutUtilsCI.Average());
            
            // Задача 3
            results.AccuracyResults = Task3_AccuracyVsReplications();
            
            // Задача 4
            results.TransientResults = Task4_TransientPeriodAnalysis(1000);
            
            // Задача 5
            var continuousComparison = Task5_ContinuousRunComparison(3000);
            results.ContinuousComparison = continuousComparison;
            
            // Задача 6
            var (sensitivityResults, mostSensitive, range) = Task6_SensitivityAnalysis();
            results.SensitivityResults = sensitivityResults;
            results.MostSensitiveParam = mostSensitive;
            results.SensitivityRange = range;
            
            return results;
        }
    }
    
    // ====================================================
    // Генератор HTML-отчета для ЛР2
    // ====================================================

public static class Lab2ReportGenerator
{
    // опции JSON для встраивания в JS
    private static readonly JsonSerializerOptions JsOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    // Путь к шаблону — поправьте при необходимости
    private const string TemplateFileName = "D:\\UNIVER\\4_course\\SAIMMOD\\WholesaleStoreSimulation\\FoodStoreSimulation\\lab3template.html";

    public static void GenerateFullReport(Lab2Results results, string fileName = "lab3_report.html")
    {
        try
        {
            string template = LoadTemplate();
            string allChartsHtml = GenerateAllChartsHtml(results);
            string chartFunctions = GetChartFunctions();
            string chartCreationScript = GenerateChartCreationScript(results);

            template = template
                .Replace("{{AnalysisTime}}", results.AnalysisTime.ToString("dd.MM.yyyy HH:mm"))
                .Replace("{{Config.SimulationDuration}}", results.Config?.SimulationDuration.ToString() ?? "—")
                .Replace("{{Config.CheckoutCount}}", results.Config?.CheckoutCount.ToString() ?? "—")
                .Replace("{{Config.DepartmentCount}}", results.Config?.DepartmentCount.ToString() ?? "—")
                .Replace("{{ALL_CHARTS}}", allChartsHtml)
                .Replace("{{CHART_FUNCTIONS}}", chartFunctions)
                .Replace("{{CHART_CREATION_SCRIPT}}", chartCreationScript);

            var outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
            File.WriteAllText(outPath, template, Encoding.UTF8);
            Console.WriteLine("✅ Отчёт сохранён: " + outPath);
        }
        catch (Exception ex)
        {
            Console.WriteLine("❌ Ошибка генерации отчёта: " + ex);
        }
    }

    private static string LoadTemplate()
    {
        // сначала ищем в рабочей директории
        if (File.Exists(TemplateFileName))
            return File.ReadAllText(TemplateFileName, Encoding.UTF8);

        // пробуем директорию приложения
        var basePath = AppDomain.CurrentDomain.BaseDirectory;
        var alt = Path.Combine(basePath, TemplateFileName);
        if (File.Exists(alt))
            return File.ReadAllText(alt, Encoding.UTF8);

        throw new FileNotFoundException($"Шаблон {TemplateFileName} не найден. Поместите файл в каталог приложения.");
    }

    // ---------------- генерация секций HTML ----------------
    private static string GenerateAllChartsHtml(Lab2Results r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(GenerateTask1Html(r));
        sb.AppendLine(GenerateTask2Html(r));
        sb.AppendLine(GenerateTask3Html(r));
        sb.AppendLine(GenerateTask4Html(r));
        sb.AppendLine(GenerateTask5Html(r));
        sb.AppendLine(GenerateTask6Html(r));
        return sb.ToString();
    }

    private static string GenerateTask1Html(Lab2Results r)
    {
        if (r.SystemTimesForNormality == null || r.CheckoutUtilsForNormality == null) return "";
        return $@"
<div class=""chart-container"">
  <h3><span class=""task-number"">1</span> Проверка нормальности (χ² — критерий с объединением бинов)</h3>
  <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
    <div>
      <h4>Распределение времени в системе (1000 прогонов)</h4>
      <canvas id=""normalitySysChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>χ²:</strong> {r.SystemTimeStats.chi2:F4}, <strong>df:</strong> {r.SystemTimeStats.df}, <strong>p:</strong> {r.SystemTimeStats.pValue:F4}</div>
        <div><strong>Вывод:</strong> {(r.SystemTimeStats.isNormal ? "Нормальность принята" : "Нормальность отвергнута")}</div>
        <div class=""muted"">Бины с частотой &lt; 5 объединены. Красная линия показывает уровень χ²</div>
      </div>
    </div>
    <div>
      <h4>Распределение загрузки касс (1000 прогонов)</h4>
      <canvas id=""normalityUtilChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>χ²:</strong> {r.UtilizationStats.chi2:F4}, <strong>df:</strong> {r.UtilizationStats.df}, <strong>p:</strong> {r.UtilizationStats.pValue:F4}</div>
        <div><strong>Вывод:</strong> {(r.UtilizationStats.isNormal ? "Нормальность принята" : "Нормальность отвергнута")}</div>
      </div>
    </div>
  </div>
</div>";
    }

    private static string GenerateTask2Html(Lab2Results r)
    {
        if (r.SystemTimesForCI == null || r.CheckoutUtilsForCI == null) return "";

        return $@"
<div class=""chart-container"">
  <h3><span class=""task-number"">2</span> Точечные и интервальные оценки (20 прогонов, α=0.05)</h3>
  <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
    <div>
      <h4>Время в системе по прогонам</h4>
      <canvas id=""ciSysChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>Mean:</strong> {r.SystemTimeCI.mean:F3} мин</div>
        <div><strong>95% CI:</strong> [{r.SystemTimeCI.lower:F3}, {r.SystemTimeCI.upper:F3}]</div>
        <div><strong>Полуширина:</strong> ±{r.SystemTimeCI.margin:F3} мин ({(r.SystemTimeCI.mean != 0 ? r.SystemTimeCI.margin / r.SystemTimeCI.mean * 100 : 0):F2}%)</div>
      </div>
    </div>
    <div>
      <h4>Загрузка касс по прогонам</h4>
      <canvas id=""ciUtilChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>Mean:</strong> {(r.UtilizationCI.mean*100):F2}%</div>
        <div><strong>95% CI:</strong> [{(r.UtilizationCI.lower*100):F2}%, {(r.UtilizationCI.upper*100):F2}%]</div>
        <div><strong>Полуширина:</strong> ±{(r.UtilizationCI.margin*100):F2}%</div>
      </div>
    </div>
  </div>
  <div style=""margin-top:20px;"">
    <h4>Сводка доверительных интервалов</h4>
    <canvas id=""ciSummaryChart""></canvas>
  </div>
</div>";
    }
    
    private static string GenerateTask3Html(Lab2Results r)
    {
        if (r.AccuracyResults == null || r.AccuracyResults.Count == 0) return "";
        var recommended = r.AccuracyResults.FirstOrDefault(x => x.SystemTimeError <= 5.0)?.Replications ?? r.AccuracyResults.Last().Replications;
        return $@"
<div class=""chart-container"">
  <h3><span class=""task-number"">3</span> Зависимость точности от количества прогонов</h3>
  <canvas id=""accuracyChart""></canvas>
  <div class=""chart-stats"">
    <div><strong>Рекомендация (5%):</strong> ~{recommended} прогонов</div>
    <div class=""muted"">Пояснение: значение определено как минимальное N, где относительная погрешность (по времени в системе) ≤ 5%.</div>
  </div>
</div>";
    }

    private static string GenerateTask4Html(Lab2Results r)
    {
        if (r.TransientResults == null || r.TransientResults.Count == 0) return "";

        var rows = new StringBuilder();
        foreach (var seg in r.TransientResults)
        {
            rows.AppendLine($"<tr><td>{seg.SegmentNumber}</td><td>{seg.StartTime:F0} - {seg.EndTime:F0}</td><td>{seg.MeanTime:F3}</td><td>{seg.StdDev:F3}</td></tr>");
        }

        return $@"
<div class=""chart-container"">
  <h3><span class=""task-number"">4</span> Анализ переходного периода</h3>
  <div style=""display:grid;grid-template-columns:2fr 1fr;gap:12px;"">
    <div>
      <h4>Временной ряд — Время в системе</h4>
      <canvas id=""transientSeriesChart""></canvas>
      <div class=""chart-stats"">
        <div class=""muted"">График построен по сегментам переходного периода</div>
      </div>
    </div>
    <div>
      <h4>Сегменты переходного периода</h4>
      <table><thead><tr><th>#</th><th>Время</th><th>Mean</th><th>σ</th></tr></thead><tbody>{rows}</tbody></table>
    </div>
  </div>
</div>";
    }

    private static string GenerateTask5Html(Lab2Results r)
    {
        if (r.ContinuousComparison == null) return "";

        var comparison = r.ContinuousComparison;
        
        return $@"
<div class=""chart-container"">
  <h3><span class=""task-number"">5</span> Сравнение 15 прогонов и одного длинного прогона</h3>
  <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
    <div>
      <h4>Сравнение времени в системе</h4>
      <canvas id=""continuousSysChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>15 прогонов:</strong> {comparison.ShortRunMeanSystemTime:F2} ± {comparison.ShortRunStdSystemTime:F2} мин</div>
        <div><strong>Длинный прогон:</strong> {comparison.LongRunSystemTime:F2} мин</div>
        <div><strong>Разница:</strong> {comparison.SystemTimeDifferencePercent:F1}% {(comparison.SystemTimeDifferencePercent <= 5.0 ? "✓" : "✗")}</div>
      </div>
    </div>
    <div>
      <h4>Сравнение загрузки касс</h4>
      <canvas id=""continuousUtilChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>15 прогонов:</strong> {(comparison.ShortRunMeanUtilization*100):F1} ± {(comparison.ShortRunStdUtilization*100):F1}%</div>
        <div><strong>Длинный прогон:</strong> {(comparison.LongRunCheckoutUtil*100):F1}%</div>
        <div><strong>Разница:</strong> {comparison.UtilizationDifferencePercent:F1}% {(comparison.UtilizationDifferencePercent <= 5.0 ? "✓" : "✗")}</div>
      </div>
    </div>
  </div>
  
  <div style=""margin-top:20px;padding:15px;background-color:{(comparison.IsContinuousFeasible ? "#e8f5e8" : "#ffe8e8")};border-radius:8px;border-left:4px solid {(comparison.IsContinuousFeasible ? "#4CAF50" : "#f44336")};"">
    <h4>Вывод и рекомендация</h4>
    <p><strong>{(comparison.IsContinuousFeasible ? "✓ МОЖНО использовать непрерывный прогон" : "✗ НЕЛЬЗЯ использовать непрерывный прогон")}</strong></p>
    <p class=""muted"">{comparison.Recommendation}</p>
    <p class=""muted"">Критерий: разница между средними значениями 15 прогонов и одного длинного прогона должна быть ≤ 5%</p>
  </div>
</div>";
    }

    private static string GenerateTask6Html(Lab2Results r)
{
    if (r.SensitivityResults == null || r.SensitivityResults.Count == 0)
        return "";

    var conclusionSys = $"Наиболее чувствительный параметр: {r.MostSensitiveParam ?? "—"}. Диапазон изменения среднего времени: {r.SensitivityRange:F3} мин.";

    return $@"
<div class=""chart-container"">
  <h3><span class=""task-number"">6</span> Чувствительность откликов</h3>
  <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
    <div>
      <h4>Время в системе по вариациям параметров</h4>
      <canvas id=""sensitivitySysChart""></canvas>
    </div>
    <div>
      <h4>Загрузка касс по вариациям параметров</h4>
      <canvas id=""sensitivityUtilChart""></canvas>
    </div>
  </div>
  
  <div style=""margin-top:20px;"">
    <h4>Сравнение чувствительности параметров</h4>
    <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
      <div>
        <h5>Диапазон изменения времени в системе</h5>
        <canvas id=""sensitivityRangeSysChart""></canvas>
      </div>
      <div>
        <h5>Диапазон изменения загрузки касс</h5>
        <canvas id=""sensitivityRangeUtilChart""></canvas>
      </div>
    </div>
  </div>
  
  <div style=""margin-top:20px;"">
    <h4>Нормализованная чувствительность</h4>
    <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
      <div>
        <h5>Относительное влияние на время</h5>
        <canvas id=""normalizedSensitivitySysChart""></canvas>
      </div>
      <div>
        <h5>Относительное влияние на загрузку</h5>
        <canvas id=""normalizedSensitivityUtilChart""></canvas>
      </div>
    </div>
  </div>
  
  <div style=""margin-top:12px"">
    <h4>Итог</h4>
    <div class=""chart-stats"">
      <div>{conclusionSys}</div>
      <div class=""muted"">Рекомендация: для параметров с большим диапазоном изменения требуется более точная их настройка</div>
      <div class=""muted"">Примечание: Нормализованная чувствительность показывает влияние на 1 единицу изменения параметра</div>
    </div>
  </div>
</div>";
}

    // ---------------- создание скрипта (встраивание данных) ----------------
    private static string GenerateChartCreationScript(Lab2Results r)
    {
        var sb = new StringBuilder();

        // Task1: нормальности
        if (r.SystemTimesForNormality != null)
        {
            var sysJson = JsonSerializer.Serialize(r.SystemTimesForNormality, JsOptions);
            var utilJson = JsonSerializer.Serialize(r.CheckoutUtilsForNormality.Select(x => x * 100).ToList(), JsOptions);

            sb.AppendLine($"createNormalityChart('normalitySysChart', {sysJson}, 'Время в системе (мин)', '#4A90E2', {r.SystemTimeStats.chi2.ToString(CultureInfo.InvariantCulture)}, {r.SystemTimeStats.df.ToString(CultureInfo.InvariantCulture)});");
            sb.AppendLine($"createNormalityChart('normalityUtilChart', {utilJson}, 'Загрузка касс (%)', '#50E3C2', {r.UtilizationStats.chi2.ToString(CultureInfo.InvariantCulture)}, {r.UtilizationStats.df.ToString(CultureInfo.InvariantCulture)});");
        }

        // Task2: CI
        if (r.SystemTimesForCI != null)
        {
            var sysCiData = new
            {
                runValues = r.SystemTimesForCI,
                mean = r.SystemTimeCI.mean,
                lower = r.SystemTimeCI.lower,
                upper = r.SystemTimeCI.upper,
                margin = r.SystemTimeCI.margin
            };
        
            var utilCiData = new
            {
                runValues = r.CheckoutUtilsForCI.Select(x => x * 100).ToList(),
                mean = r.UtilizationCI.mean * 100,
                lower = r.UtilizationCI.lower * 100,
                upper = r.UtilizationCI.upper * 100,
                margin = r.UtilizationCI.margin * 100
            };
        
            var sysCiJson = JsonSerializer.Serialize(sysCiData, JsOptions);
            var utilCiJson = JsonSerializer.Serialize(utilCiData, JsOptions);
        
            // Создаем данные для сводного графика
            var ciSummaryData = new[]
            {
                new { parameter = "Время в системе", mean = r.SystemTimeCI.mean, lower = r.SystemTimeCI.lower, upper = r.SystemTimeCI.upper },
                new { parameter = "Загрузка касс", mean = r.UtilizationCI.mean * 100, lower = r.UtilizationCI.lower * 100, upper = r.UtilizationCI.upper * 100 }
            };
            var ciSummaryJson = JsonSerializer.Serialize(ciSummaryData, JsOptions);

            sb.AppendLine($"createCIRunChart('ciSysChart', {sysCiJson}, 'Время в системе (мин)', '#4A90E2');");
            sb.AppendLine($"createCIRunChart('ciUtilChart', {utilCiJson}, 'Загрузка касс (%)', '#50E3C2');");
            sb.AppendLine($"createCISummaryChart('ciSummaryChart', {ciSummaryJson});");
        }

        // Task3 accuracy
        if (r.AccuracyResults != null && r.AccuracyResults.Count > 0)
        {
            var accDto = r.AccuracyResults.Select(a => new { n = a.Replications, sysError = a.SystemTimeError, utilError = a.UtilizationError }).ToList();
            var accJson = JsonSerializer.Serialize(accDto, JsOptions);
            sb.AppendLine($"createAccuracyChart('accuracyChart', {accJson});");
        }

        // Task4 transient series
        if (r.TransientResults != null && r.TransientResults.Count > 0)
        {
            var pts = r.TransientResults.Select(seg =>
            {
                var mid = (seg.StartTime + seg.EndTime) / 2.0;
                return new { time = mid, value = seg.MeanTime };
            }).ToList();
            var ptsJson = JsonSerializer.Serialize(pts, JsOptions);
        
            // Вычисляем среднее значение всех точек
            double avgValue = r.TransientResults.Average(seg => seg.MeanTime);
            sb.AppendLine($"createTimeSeriesChart('transientSeriesChart', {ptsJson}, 'Время в системе (мин)', {avgValue.ToString(CultureInfo.InvariantCulture)});");
        }

        // Task5 ACF
        if (r.ContinuousComparison != null)
        {
            var comparison = r.ContinuousComparison;
            
            var sysComparisonData = new
            {
                shortRuns = comparison.SystemTimesShort,
                longRun = comparison.LongRunSystemTime,
                shortMean = comparison.ShortRunMeanSystemTime,
                shortStd = comparison.ShortRunStdSystemTime,
                diffPercent = comparison.SystemTimeDifferencePercent
            };
            
            var utilComparisonData = new
            {
                shortRuns = comparison.CheckoutUtilsShort?.Select(x => x * 100).ToList(),
                longRun = comparison.LongRunCheckoutUtil * 100,
                shortMean = comparison.ShortRunMeanUtilization * 100,
                shortStd = comparison.ShortRunStdUtilization * 100,
                diffPercent = comparison.UtilizationDifferencePercent
            };
            
            var sysJson = JsonSerializer.Serialize(sysComparisonData, JsOptions);
            var utilJson = JsonSerializer.Serialize(utilComparisonData, JsOptions);

            sb.AppendLine($"createContinuousComparisonChart('continuousSysChart', {sysJson}, 'Время в системе (мин)', '#4A90E2');");
            sb.AppendLine($"createContinuousComparisonChart('continuousUtilChart', {utilJson}, 'Загрузка касс (%)', '#50E3C2');");
        }

        // Task6 sensitivity
        if (r.SensitivityResults != null && r.SensitivityResults.Count > 0)
        {
            var sensJson = JsonSerializer.Serialize(r.SensitivityResults, JsOptions);
            sb.AppendLine($"createSensitivityChart('sensitivitySysChart', {sensJson}, 'system');");
            sb.AppendLine($"createSensitivityChart('sensitivityUtilChart', {sensJson}, 'util');");
        
            // Добавляем новые гистограммы
            sb.AppendLine($"createSensitivityRangeChart('sensitivityRangeSysChart', {sensJson}, 'system');");
            sb.AppendLine($"createSensitivityRangeChart('sensitivityRangeUtilChart', {sensJson}, 'util');");
            sb.AppendLine($"createNormalizedSensitivityChart('normalizedSensitivitySysChart', {sensJson}, 'system');");
            sb.AppendLine($"createNormalizedSensitivityChart('normalizedSensitivityUtilChart', {sensJson}, 'util');");
        }

        return sb.ToString();
    }

    // ------------------ JS functions (вставляются в шаблон) ------------------
    private static string GetChartFunctions()
    {
        return @"
    function ensureArray(a) { return a || []; }

    // Normality: histogram with chi-square line
    function createNormalityChart(canvasId, data, label, color, chi2, df) {
        try {
            const arr = ensureArray(data);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            const bins = 15;
            if (arr.length === 0) {
                canvas.getContext('2d').fillText('Нет данных', 10, 20);
                return;
            }
            const min = Math.min(...arr);
            const max = Math.max(...arr);
            const w = (max - min) || 1;
            const binW = w / bins;
            const hist = new Array(bins).fill(0);
            arr.forEach(v => {
                let idx = Math.floor((v - min) / binW);
                if (idx < 0) idx = 0;
                if (idx >= bins) idx = bins - 1;
                hist[idx]++;
            });
            const labels = [];
            for (let i=0;i<bins;i++){
                const start = min + i*binW;
                const mid = start + binW/2;
                labels.push(mid.toFixed(2));
            }
            
            // Рассчитываем высоту для линии хи-квадрата (средняя частота)
            const avgFreq = hist.reduce((a, b) => a + b, 0) / bins;
            const chiLineY = avgFreq * 1.5; // Позиция выше средней частоты
            
            // Рассчитываем теоретические частоты для нормального распределения
            const mean = arr.reduce((a, b) => a + b, 0) / arr.length;
            const std = Math.sqrt(arr.reduce((a, b) => a + Math.pow(b - mean, 2), 0) / arr.length);
            
            const theoreticalFreqs = [];
            for (let i = 0; i < bins; i++) {
                const binStart = min + i * binW;
                const binEnd = binStart + binW;
                // Вероятность попадания в бинормальное распределение
                const zStart = (binStart - mean) / std;
                const zEnd = (binEnd - mean) / std;
                const prob = normalCDF(zEnd) - normalCDF(zStart);
                theoreticalFreqs.push(prob * arr.length);
            }
            
            new Chart(canvas, {
                type: 'bar',
                data: {
                    labels: labels,
                    datasets: [
                        { 
                            label: 'Частотное распределение', 
                            data: hist, 
                            backgroundColor: color+'88', 
                            borderColor: color, 
                            borderWidth: 1 
                        },
                        {
                            label: 'Теоретическое нормальное распределение',
                            data: theoreticalFreqs,
                            type: 'line',
                            borderColor: '#7ED321',
                            borderWidth: 2,
                            fill: false,
                            pointRadius: 0,
                            tension: 0.3
                        }
                    ]
                },
                options: {
                    responsive: true,
                    scales: { 
                        x: { 
                            title: { 
                                display: true, 
                                text: label 
                            } 
                        }, 
                        y: { 
                            beginAtZero: true, 
                            title: {
                                display: true,
                                text: 'Частота'
                            } 
                        } 
                    },
                    plugins: { 
                        legend: { 
                            position: 'top' 
                        }
                    }
                },
                plugins: [{
                    id: 'chiSquareLine',
                    afterDraw: function(chart) {
                        const ctx = chart.ctx;
                        const yScale = chart.scales.y;
                        
                        // Рисуем горизонтальную линию хи-квадрата
                        const chiLineYPos = yScale.getPixelForValue(chiLineY);
                        
                        ctx.save();
                        ctx.strokeStyle = '#D0021B';
                        ctx.lineWidth = 2;
                        ctx.setLineDash([5, 5]);
                        ctx.beginPath();
                        ctx.moveTo(chart.chartArea.left, chiLineYPos);
                        ctx.lineTo(chart.chartArea.right, chiLineYPos);
                        ctx.stroke();
                        
                        // Добавляем подпись
                        ctx.fillStyle = '#D0021B';
                        ctx.font = 'bold 12px sans-serif';
                        ctx.textAlign = 'right';
                        ctx.fillText('χ² = ' + chi2.toFixed(2) + ' (df=' + df + ')', 
                                    chart.chartArea.right - 10, chiLineYPos - 5);
                        ctx.restore();
                    }
                }]
            });
            
            // Вспомогательная функция для CDF нормального распределения
            function normalCDF(z) {
                const t = 1 / (1 + 0.2316419 * Math.abs(z));
                const d = 0.3989423 * Math.exp(-z * z / 2);
                let prob = d * t * (0.3193815 + t * (-0.3565638 + t * (1.781478 + t * (-1.821256 + t * 1.330274))));
                if (z > 0) prob = 1 - prob;
                return prob;
            }
        } catch(e){ console.error('createNormalityChart', e); }
    }

    // CI chart: показывает значения по прогонам и доверительный интервал
    function createCIRunChart(canvasId, ciData, label, color) {
        try {
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            const runValues = ciData.runValues || [];
            const labels = runValues.map((_, i) => 'Прогон ' + (i + 1));
            
            new Chart(canvas, {
                type: 'scatter',
                data: {
                    labels: labels,
                    datasets: [
                        {
                            label: 'Значения прогонов',
                            data: runValues.map((value, i) => ({ x: i + 1, y: value })),
                            backgroundColor: color+'99',
                            borderColor: color,
                            borderWidth: 1,
                            pointRadius: 5,
                            pointHoverRadius: 7
                        },
                        {
                            label: 'Среднее значение',
                            data: [{ x: 1, y: ciData.mean }, { x: runValues.length, y: ciData.mean }],
                            type: 'line',
                            borderColor: '#D0021B',
                            borderWidth: 2,
                            borderDash: [5, 5],
                            fill: false,
                            pointRadius: 0,
                            tension: 0
                        },
                        {
                            label: 'Верхняя граница CI',
                            data: [{ x: 1, y: ciData.upper }, { x: runValues.length, y: ciData.upper }],
                            type: 'line',
                            borderColor: '#F5A623',
                            borderWidth: 1.5,
                            borderDash: [3, 3],
                            fill: false,
                            pointRadius: 0,
                            tension: 0
                        },
                        {
                            label: 'Нижняя граница CI',
                            data: [{ x: 1, y: ciData.lower }, { x: runValues.length, y: ciData.lower }],
                            type: 'line',
                            borderColor: '#F5A623',
                            borderWidth: 1.5,
                            borderDash: [3, 3],
                            fill: false,
                            pointRadius: 0,
                            tension: 0
                        }
                    ]
                },
                options: {
                    responsive: true,
                    plugins: {
                        legend: { 
                            position: 'top',
                            labels: {
                                usePointStyle: true,
                                pointStyle: 'line'
                            }
                        },
                        tooltip: {
                            callbacks: {
                                label: function(context) {
                                    if (context.datasetIndex === 0) {
                                        return 'Прогон ' + context.parsed.x + ': ' + context.parsed.y.toFixed(3) + 
                                               (label.includes('%') ? '%' : ' мин');
                                    } else if (context.datasetIndex === 1) {
                                        return 'Среднее: ' + ciData.mean.toFixed(3) + (label.includes('%') ? '%' : ' мин');
                                    } else if (context.datasetIndex === 2) {
                                        return 'Верхняя граница CI: ' + ciData.upper.toFixed(3) + (label.includes('%') ? '%' : ' мин');
                                    } else {
                                        return 'Нижняя граница CI: ' + ciData.lower.toFixed(3) + (label.includes('%') ? '%' : ' мин');
                                    }
                                }
                            }
                        }
                    },
                    scales: { 
                        x: {
                            type: 'linear',
                            min: 0.5,
                            max: runValues.length + 0.5,
                            title: {
                                display: true,
                                text: 'Номер прогона'
                            },
                            ticks: {
                                stepSize: 1,
                                callback: function(value) {
                                    return value >= 1 && value <= runValues.length ? 'Прогон ' + Math.round(value) : '';
                                }
                            }
                        },
                        y: { 
                            title: {
                                display: true,
                                text: label
                            },
                            ticks: {
                                callback: function(value) {
                                    return value.toFixed(1) + (label.includes('%') ? '%' : '');
                                }
                            }
                        } 
                    }
                },
                plugins: [{
                    id: 'ciArea',
                    afterDraw: function(chart) {
                        if (ciData.lower !== undefined && ciData.upper !== undefined) {
                            const ctx = chart.ctx;
                            const xScale = chart.scales.x;
                            const yScale = chart.scales.y;
                            
                            const yLower = yScale.getPixelForValue(ciData.lower);
                            const yUpper = yScale.getPixelForValue(ciData.upper);
                            const xLeft = xScale.getPixelForValue(0.5);
                            const xRight = xScale.getPixelForValue(runValues.length + 0.5);
                            
                            ctx.save();
                            ctx.fillStyle = '#F5A62322';
                            ctx.fillRect(xLeft, yUpper, xRight - xLeft, yLower - yUpper);
                            
                            // Подписи границ
                            ctx.fillStyle = '#F5A623';
                            ctx.font = '11px sans-serif';
                            ctx.textAlign = 'left';
                            ctx.fillText('CI: ' + ciData.lower.toFixed(2) + ' - ' + ciData.upper.toFixed(2), 
                                        xLeft + 10, (yLower + yUpper) / 2);
                            ctx.restore();
                        }
                    }
                }]
            });
        } catch(e){ console.error('createCIRunChart', e); }
    }

    // Сводный график доверительных интервалов
    function createCISummaryChart(canvasId, summaryData) {
        try {
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            const labels = summaryData.map(item => item.parameter);
            const means = summaryData.map(item => item.mean);
            const lowers = summaryData.map(item => item.lower);
            const uppers = summaryData.map(item => item.upper);
            
            new Chart(canvas, {
                type: 'bar',
                data: {
                    labels: labels,
                    datasets: [
                        {
                            label: 'Среднее значение',
                            data: means,
                            backgroundColor: ['#4A90E2CC', '#50E3C2CC'],
                            borderColor: ['#4A90E2', '#50E3C2'],
                            borderWidth: 1
                        }
                    ]
                },
                options: {
                    responsive: true,
                    plugins: {
                        legend: { display: false },
                        tooltip: {
                            callbacks: {
                                label: function(context) {
                                    const index = context.dataIndex;
                                    return [
                                        'Среднее: ' + means[index].toFixed(3) + (index === 1 ? '%' : ' мин'),
                                        'Доверительный интервал: [' + lowers[index].toFixed(3) + ', ' + uppers[index].toFixed(3) + ']' + (index === 1 ? '%' : '')
                                    ];
                                }
                            }
                        }
                    },
                    scales: { 
                        y: { 
                            beginAtZero: true,
                            title: {
                                display: true,
                                text: 'Значение'
                            }
                        } 
                    }
                },
                plugins: [{
                    id: 'ciErrorBars',
                    afterDraw: function(chart) {
                        const ctx = chart.ctx;
                        const meta = chart.getDatasetMeta(0);
                        
                        ctx.save();
                        ctx.strokeStyle = '#333';
                        ctx.lineWidth = 2;
                        
                        meta.data.forEach((bar, index) => {
                            const x = bar.x;
                            const yUpper = chart.scales.y.getPixelForValue(uppers[index]);
                            const yLower = chart.scales.y.getPixelForValue(lowers[index]);
                            
                            // Вертикальная линия
                            ctx.beginPath();
                            ctx.moveTo(x, yUpper);
                            ctx.lineTo(x, yLower);
                            ctx.stroke();
                            
                            // Горизонтальные черточки
                            ctx.beginPath();
                            ctx.moveTo(x - 6, yUpper);
                            ctx.lineTo(x + 6, yUpper);
                            ctx.moveTo(x - 6, yLower);
                            ctx.lineTo(x + 6, yLower);
                            ctx.stroke();
                            
                            // Подпись диапазона
                            ctx.fillStyle = '#333';
                            ctx.font = '10px sans-serif';
                            ctx.textAlign = 'center';
                            const range = (uppers[index] - lowers[index]).toFixed(2);
                            ctx.fillText('±' + (range/2).toFixed(2), x, yLower + 15);
                        });
                        
                        ctx.restore();
                    }
                }]
            });
        } catch(e){ console.error('createCISummaryChart', e); }
    }

    // Accuracy chart
    function createAccuracyChart(canvasId, accuracyData) {
        try {
            const data = ensureArray(accuracyData);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            if (data.length===0) { 
                canvas.getContext('2d').fillText('Нет данных', 10, 20); 
                return; 
            }
            const labels = data.map(d=>d.n);
            const sys = data.map(d=>d.sysError);
            const util = data.map(d=>d.utilError);
            new Chart(canvas, {
                type: 'line',
                data: { 
                    labels: labels, 
                    datasets: [
                        { 
                            label: 'Погрешность времени (%)', 
                            data: sys, 
                            borderColor: '#4A90E2', 
                            backgroundColor: '#4A90E220', 
                            fill: true, 
                            tension: 0.25 
                        },
                        { 
                            label: 'Погрешность загрузки (%)', 
                            data: util, 
                            borderColor: '#50E3C2', 
                            backgroundColor: '#50E3C220', 
                            fill: true, 
                            tension: 0.25 
                        }
                    ]
                },
                options: { 
                    responsive: true, 
                    plugins: { 
                        legend: { 
                            position: 'top' 
                        } 
                    }, 
                    scales: { 
                        y: { 
                            beginAtZero: true, 
                            title: {
                                display: true,
                                text: 'Относительная погрешность (%)'
                            } 
                        }, 
                        x: { 
                            title: {
                                display: true,
                                text: 'Количество прогонов'
                            } 
                        } 
                    } 
                }
            });
        } catch(e){ console.error('createAccuracyChart', e); }
    }

    // Time series chart
    function createTimeSeriesChart(canvasId, series, label, averageValue) {
        try {
            const arr = ensureArray(series);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            let points = [];
            if (arr.length>0 && typeof arr[0] === 'object' && arr[0].hasOwnProperty('time')) {
                points = arr.map(p => ({ x: p.time, y: p.value }));
            } else {
                points = arr.map((v,i) => ({ x: i, y: v }));
            }
            
            // Создаем данные для средней линии
            const minX = Math.min(...points.map(p => p.x));
            const maxX = Math.max(...points.map(p => p.x));
            const avgLinePoints = [
                { x: minX, y: averageValue },
                { x: maxX, y: averageValue }
            ];
            
            new Chart(canvas, {
                type: 'scatter',
                data: { 
                    datasets: [
                        {
                            label: label || 'Временной ряд', 
                            data: points, 
                            borderColor: '#2c5282',
                            backgroundColor: '#2c5282',
                            pointRadius: 4,
                            fill: false
                        },
                        {
                            label: 'Среднее значение',
                            data: avgLinePoints,
                            type: 'line',
                            borderColor: '#D0021B',
                            borderWidth: 2,
                            borderDash: [5, 5],
                            fill: false,
                            pointRadius: 0,
                            tension: 0
                        }
                    ]
                },
                options: { 
                    responsive: true, 
                    scales: { 
                        x: { 
                            type: 'linear', 
                            title: {
                                display: true,
                                text: 'Модельное время (мин)'
                            }
                        }, 
                        y: { 
                            title: {
                                display: true,
                                text: label
                            }, 
                            beginAtZero: false 
                        } 
                    }, 
                    plugins: { 
                        legend: { 
                            position: 'top' 
                        } 
                    } 
                },
                plugins: [{
                    id: 'averageLabel',
                    afterDraw: function(chart) {
                        const ctx = chart.ctx;
                        const yScale = chart.scales.y;
                        const avgLineY = yScale.getPixelForValue(averageValue);
                        
                        ctx.save();
                        ctx.fillStyle = '#D0021B';
                        ctx.font = 'bold 12px sans-serif';
                        ctx.textAlign = 'left';
                        ctx.fillText('Среднее: ' + averageValue.toFixed(2), 
                                    chart.chartArea.left + 10, avgLineY - 10);
                        ctx.restore();
                    }
                }]
            });
        } catch(e){ console.error('createTimeSeriesChart', e); }
    }

    // Comparison chart: 15 runs vs 1 long run
    function createContinuousComparisonChart(canvasId, comparisonData, label, color) {
        try {
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            const shortRuns = comparisonData.shortRuns || [];
            const labels = shortRuns.map((_, i) => 'Прогон ' + (i + 1));
            
            new Chart(canvas, {
                type: 'scatter',
                data: {
                    labels: labels,
                    datasets: [
                        {
                            label: '15 коротких прогонов',
                            data: shortRuns.map((value, i) => ({ x: i + 1, y: value })),
                            backgroundColor: color+'99',
                            borderColor: color,
                            borderWidth: 1,
                            pointRadius: 4,
                            pointHoverRadius: 6
                        },
                        {
                            label: 'Среднее 15 прогонов',
                            data: [
                                { x: 0.5, y: comparisonData.shortMean },
                                { x: shortRuns.length + 0.5, y: comparisonData.shortMean }
                            ],
                            type: 'line',
                            borderColor: color,
                            borderWidth: 2,
                            borderDash: [5, 5],
                            fill: false,
                            pointRadius: 0,
                            tension: 0
                        },
                        {
                            label: 'Один длинный прогон',
                            data: [
                                { x: 0.5, y: comparisonData.longRun },
                                { x: shortRuns.length + 0.5, y: comparisonData.longRun }
                            ],
                            type: 'line',
                            borderColor: '#D0021B',
                            borderWidth: 3,
                            fill: false,
                            pointRadius: 0,
                            tension: 0
                        }
                    ]
                },
                options: {
                    responsive: true,
                    plugins: {
                        legend: { 
                            position: 'top',
                            labels: {
                                usePointStyle: true,
                                pointStyle: 'circle'
                            }
                        },
                        tooltip: {
                            callbacks: {
                                label: function(context) {
                                    if (context.datasetIndex === 0) {
                                        return 'Прогон ' + context.parsed.x + ': ' + context.parsed.y.toFixed(2) + 
                                               (label.includes('%') ? '%' : ' мин');
                                    } else if (context.datasetIndex === 1) {
                                        return 'Среднее 15 прогонов: ' + comparisonData.shortMean.toFixed(2) + 
                                               (label.includes('%') ? '%' : ' мин') + ' ± ' + comparisonData.shortStd.toFixed(2);
                                    } else {
                                        return 'Длинный прогон: ' + comparisonData.longRun.toFixed(2) + 
                                               (label.includes('%') ? '%' : ' мин');
                                    }
                                }
                            }
                        }
                    },
                    scales: { 
                        x: {
                            type: 'linear',
                            min: 0,
                            max: shortRuns.length + 1,
                            title: {
                                display: true,
                                text: 'Прогоны'
                            },
                            ticks: {
                                callback: function(value) {
                                    if (value === 0) return '';
                                    if (value === shortRuns.length + 1) return '';
                                    if (value >= 1 && value <= shortRuns.length) {
                                        return Math.round(value);
                                    }
                                    return '';
                                }
                            }
                        },
                        y: { 
                            title: {
                                display: true,
                                text: label
                            },
                            ticks: {
                                callback: function(value) {
                                    return value.toFixed(1) + (label.includes('%') ? '%' : '');
                                }
                            }
                        } 
                    }
                },
                plugins: [{
                    id: 'comparisonAnnotations',
                    afterDraw: function(chart) {
                        const ctx = chart.ctx;
                        const xScale = chart.scales.x;
                        const yScale = chart.scales.y;
                        
                        // Линия +- стандартного отклонения для коротких прогонов
                        const yUpperStd = yScale.getPixelForValue(comparisonData.shortMean + comparisonData.shortStd);
                        const yLowerStd = yScale.getPixelForValue(comparisonData.shortMean - comparisonData.shortStd);
                        const xLeft = xScale.getPixelForValue(0.5);
                        const xRight = xScale.getPixelForValue(shortRuns.length + 0.5);
                        
                        ctx.save();
                        
                        // Зона стандартного отклонения
                        ctx.fillStyle = color + '22';
                        ctx.fillRect(xLeft, yUpperStd, xRight - xLeft, yLowerStd - yUpperStd);
                        
                        // Подпись разницы в процентах
                        ctx.fillStyle = comparisonData.diffPercent <= 5 ? '#4CAF50' : '#f44336';
                        ctx.font = 'bold 12px sans-serif';
                        ctx.textAlign = 'right';
                        const diffText = 'Разница: ' + comparisonData.diffPercent.toFixed(1) + '%';
                        ctx.fillText(diffText, xRight - 10, yScale.getPixelForValue(comparisonData.longRun) - 10);
                        
                        // Добавляем иконку ✓ или ✗
                        const icon = comparisonData.diffPercent <= 5 ? '✓' : '✗';
                        ctx.fillText(icon, xRight - 10, yScale.getPixelForValue(comparisonData.longRun) - 25);
                        
                        ctx.restore();
                    }
                }]
            });
        } catch(e){ console.error('createContinuousComparisonChart', e); }
    }

    // Sensitivity chart (основной график)
    function createSensitivityChart(canvasId, sensArray, mode) {
        try {
            const arr = ensureArray(sensArray);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            // Группируем по параметрам
            const groups = {};
            arr.forEach(item => {
                const param = item.parameter || 'param';
                const value = item.value || item.val || 0;
                if (!groups[param]) groups[param] = [];
                
                if (mode === 'system') {
                    groups[param].push({ x: value, y: item.meanSystemTime || 0 });
                } else {
                    groups[param].push({ x: value, y: (item.meanUtilization || 0) * 100 }); // В процентах
                }
            });
            
            const datasets = [];
            const palette = ['#4A90E2', '#50E3C2', '#F5A623', '#D0021B', '#7ED321', '#3182CE', '#8B5CF6'];
            let idx = 0;
            
            for (const key in groups) {
                const points = groups[key].sort((a, b) => a.x - b.x);
                const data = points.map(p => ({ x: p.x, y: p.y }));
                
                datasets.push({ 
                    label: key, 
                    data: data, 
                    borderColor: palette[idx % palette.length], 
                    backgroundColor: palette[idx % palette.length] + '44',
                    fill: false,
                    tension: 0.2,
                    pointRadius: 4,
                    pointHoverRadius: 6
                });
                idx++;
            }
            
            new Chart(canvas, { 
                type: 'line', 
                data: { datasets: datasets }, 
                options: { 
                    responsive: true, 
                    plugins: { 
                        legend: { 
                            position: 'top' 
                        } 
                    }, 
                    scales: { 
                        x: { 
                            type: 'linear',
                            title: {
                                display: true,
                                text: 'Значение параметра'
                            } 
                        }, 
                        y: { 
                            title: {
                                display: true,
                                text: mode === 'util' ? 'Загрузка (%)' : 'Время (мин)'
                            } 
                        } 
                    } 
                } 
            });
        } catch(e){ console.error('createSensitivityChart', e); }
    }

    // Sensitivity range comparison chart (гистограмма диапазонов)
    function createSensitivityRangeChart(canvasId, sensArray, mode) {
        try {
            const arr = ensureArray(sensArray);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            // Группируем по параметрам
            const paramData = {};
            arr.forEach(item => {
                const param = item.parameter || 'param';
                if (!paramData[param]) {
                    paramData[param] = {
                        values: [],
                        systemTimes: [],
                        utilizations: []
                    };
                }
                paramData[param].values.push(item.value || 0);
                paramData[param].systemTimes.push(item.meanSystemTime || 0);
                paramData[param].utilizations.push(item.meanUtilization || 0);
            });
            
            // Рассчитываем диапазоны для каждого параметра
            const params = Object.keys(paramData);
            const ranges = [];
            const minValues = [];
            const maxValues = [];
            
            params.forEach(param => {
                const data = paramData[param];
                if (mode === 'system') {
                    const times = data.systemTimes;
                    if (times.length > 0) {
                        const min = Math.min(...times);
                        const max = Math.max(...times);
                        ranges.push(max - min);
                        minValues.push(min);
                        maxValues.push(max);
                    } else {
                        ranges.push(0);
                        minValues.push(0);
                        maxValues.push(0);
                    }
                } else {
                    const utils = data.utilizations;
                    if (utils.length > 0) {
                        const min = Math.min(...utils);
                        const max = Math.max(...utils);
                        ranges.push((max - min) * 100); // В процентах
                        minValues.push(min * 100);
                        maxValues.push(max * 100);
                    } else {
                        ranges.push(0);
                        minValues.push(0);
                        maxValues.push(0);
                    }
                }
            });
            
            // Сортируем по убыванию диапазона
            const sortedIndices = ranges.map((_, i) => i)
                .sort((a, b) => ranges[b] - ranges[a]);
            
            const sortedParams = sortedIndices.map(i => params[i]);
            const sortedRanges = sortedIndices.map(i => ranges[i]);
            const sortedMin = sortedIndices.map(i => minValues[i]);
            const sortedMax = sortedIndices.map(i => maxValues[i]);
            
            new Chart(canvas, {
                type: 'bar',
                data: {
                    labels: sortedParams,
                    datasets: [{
                        label: mode === 'system' ? 'Диапазон изменения времени (мин)' : 'Диапазон изменения загрузки (%)',
                        data: sortedRanges,
                        backgroundColor: sortedRanges.map((range, i) => {
                            // Градиентная окраска: чем больше диапазон, тем темнее
                            const intensity = Math.min(range / (Math.max(...sortedRanges) || 1), 1);
                            return mode === 'system' 
                                ? `rgba(74, 144, 226, ${0.3 + intensity * 0.7})`
                                : `rgba(80, 227, 194, ${0.3 + intensity * 0.7})`;
                        }),
                        borderColor: mode === 'system' ? '#4A90E2' : '#50E3C2',
                        borderWidth: 1
                    }]
                },
                options: {
                    responsive: true,
                    plugins: {
                        legend: { display: false },
                        tooltip: {
                            callbacks: {
                                label: function(context) {
                                    const index = context.dataIndex;
                                    const unit = mode === 'system' ? ' мин' : '%';
                                    return [
                                        `Диапазон: ${sortedRanges[index].toFixed(2)}${unit}`,
                                        `Минимум: ${sortedMin[index].toFixed(2)}${unit}`,
                                        `Максимум: ${sortedMax[index].toFixed(2)}${unit}`,
                                        `Отношение: ${(sortedMax[index] / (sortedMin[index] || 1)).toFixed(2)}:1`
                                    ];
                                }
                            }
                        }
                    },
                    scales: {
                        y: {
                            beginAtZero: true,
                            title: {
                                display: true,
                                text: mode === 'system' ? 'Диапазон (мин)' : 'Диапазон (%)'
                            }
                        },
                        x: {
                            title: {
                                display: true,
                                text: 'Параметры'
                            }
                        }
                    }
                }
            });
        } catch(e){ console.error('createSensitivityRangeChart', e); }
    }

    // Normalized sensitivity chart (нормализованная чувствительность)
    function createNormalizedSensitivityChart(canvasId, sensArray, mode) {
        try {
            const arr = ensureArray(sensArray);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            // Группируем по параметрам
            const paramData = {};
            arr.forEach(item => {
                const param = item.parameter || 'param';
                if (!paramData[param]) {
                    paramData[param] = {
                        values: [],
                        systemTimes: [],
                        utilizations: []
                    };
                }
                paramData[param].values.push(item.value || 0);
                paramData[param].systemTimes.push(item.meanSystemTime || 0);
                paramData[param].utilizations.push(item.meanUtilization || 0);
            });
            
            // Рассчитываем нормализованную чувствительность
            const params = Object.keys(paramData);
            const sensitivities = [];
            const descriptions = [];
            
            params.forEach(param => {
                const data = paramData[param];
                if (data.values.length >= 2 && data.systemTimes.length >= 2) {
                    // Сортируем по значению параметра
                    const sorted = data.values
                        .map((val, i) => ({
                            value: val,
                            systemTime: data.systemTimes[i],
                            utilization: data.utilizations[i]
                        }))
                        .sort((a, b) => a.value - b.value);
                    
                    if (sorted.length > 1) {
                        const first = sorted[0];
                        const last = sorted[sorted.length - 1];
                        const deltaParam = last.value - first.value;
                        
                        if (deltaParam > 0) {
                            if (mode === 'system') {
                                const deltaResponse = last.systemTime - first.systemTime;
                                const sensitivity = deltaResponse / deltaParam;
                                sensitivities.push(sensitivity);
                                descriptions.push(`${sensitivity.toFixed(3)} мин/ед.параметра`);
                            } else {
                                const deltaResponse = (last.utilization - first.utilization) * 100; // В процентах
                                const sensitivity = deltaResponse / deltaParam;
                                sensitivities.push(sensitivity);
                                descriptions.push(`${sensitivity.toFixed(3)}%/ед.параметра`);
                            }
                        } else {
                            sensitivities.push(0);
                            descriptions.push('Нет изменения');
                        }
                    } else {
                        sensitivities.push(0);
                        descriptions.push('Недостаточно данных');
                    }
                } else {
                    sensitivities.push(0);
                    descriptions.push('Недостаточно точек');
                }
            });
            
            // Сортируем по абсолютной чувствительности
            const sortedIndices = sensitivities.map((_, i) => i)
                .sort((a, b) => Math.abs(sensitivities[b]) - Math.abs(sensitivities[a]));
            
            const sortedParams = sortedIndices.map(i => params[i]);
            const sortedSensitivities = sortedIndices.map(i => sensitivities[i]);
            const sortedDescriptions = sortedIndices.map(i => descriptions[i]);
            
            new Chart(canvas, {
                type: 'bar',
                data: {
                    labels: sortedParams,
                    datasets: [{
                        label: mode === 'system' ? 'Чувствительность (мин/ед.парам.)' : 'Чувствительность (%/ед.парам.)',
                        data: sortedSensitivities,
                        backgroundColor: sortedSensitivities.map(sens => {
                            const absSens = Math.abs(sens);
                            const maxAbs = Math.max(...sortedSensitivities.map(Math.abs)) || 1;
                            const intensity = absSens / maxAbs;
                            
                            if (sens > 0) {
                                // Положительная чувствительность (зеленый)
                                return mode === 'system' 
                                    ? `rgba(46, 204, 113, ${0.3 + intensity * 0.7})`
                                    : `rgba(39, 174, 96, ${0.3 + intensity * 0.7})`;
                            } else if (sens < 0) {
                                // Отрицательная чувствительность (красный)
                                return mode === 'system' 
                                    ? `rgba(231, 76, 60, ${0.3 + intensity * 0.7})`
                                    : `rgba(192, 57, 43, ${0.3 + intensity * 0.7})`;
                            } else {
                                // Нулевая чувствительность (серый)
                                return '#95a5a6';
                            }
                        }),
                        borderColor: sortedSensitivities.map(sens => 
                            sens > 0 ? '#2ecc71' : sens < 0 ? '#e74c3c' : '#7f8c8d'
                        ),
                        borderWidth: 1
                    }]
                },
                options: {
                    responsive: true,
                    plugins: {
                        legend: { display: false },
                        tooltip: {
                            callbacks: {
                                label: function(context) {
                                    const index = context.dataIndex;
                                    const unit = mode === 'system' ? ' мин/ед.' : '%/ед.';
                                    return [
                                        `Чувствительность: ${sortedSensitivities[index].toFixed(3)}${unit}`,
                                        `Описание: ${sortedDescriptions[index]}`,
                                        sortedSensitivities[index] > 0 ? '↑ Увеличение параметра повышает отклик' : 
                                        sortedSensitivities[index] < 0 ? '↓ Увеличение параметра снижает отклик' : 
                                        '→ Параметр не влияет на отклик'
                                    ];
                                }
                            }
                        }
                    },
                    scales: {
                        y: {
                            title: {
                                display: true,
                                text: mode === 'system' ? 'Чувствительность (мин/ед.)' : 'Чувствительность (%/ед.)'
                            }
                        },
                        x: {
                            title: {
                                display: true,
                                text: 'Параметры'
                            }
                        }
                    }
                }
            });
        } catch(e){ console.error('createNormalizedSensitivityChart', e); }
    }
";
    }
}
}
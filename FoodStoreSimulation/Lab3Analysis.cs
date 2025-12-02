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
    
    // ====================================================
    // Класс для хранения всех результатов ЛР2
    // ====================================================
    public class Lab2Results
    {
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
            int longRunReplications = 50, double duration = 1000)
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine("ЗАДАЧА 1: Проверка гипотезы о нормальности распределения откликов");
            Console.WriteLine(new string('=', 70));
            
            var (systemTimes, checkoutUtils) = StatisticalAnalyzer.RunMultipleReplications(
                _baseConfig, longRunReplications, duration);
            
            Console.WriteLine($"\nДанные: {longRunReplications} длинных прогонов по {duration} минут");
            
            // Проверка для среднего времени в системе
            Console.WriteLine("\n1. СРЕДНЕЕ ВРЕМЯ В СИСТЕМЕ:");
            var (chi2sys, dfsys, pSys, isNormalSys) = StatisticsCalculator.ChiSquareNormalityTest(systemTimes);
            Console.WriteLine($"   Хи-квадрат = {chi2sys:F4}, df = {dfsys}, p-value = {pSys:F4}");
            Console.WriteLine($"   Гипотеза о нормальности: {(isNormalSys ? "ПРИНИМАЕТСЯ (p > 0.05)" : "ОТВЕРГАЕТСЯ (p ≤ 0.05)")}");
            Console.WriteLine($"   Среднее = {systemTimes.Average():F2}, Ст.откл = {StatisticsCalculator.StdDev(systemTimes):F2}");
            
            // Проверка для загрузка касс
            Console.WriteLine("\n2. СРЕДНЯЯ ЗАГРУЗКА КАСС:");
            var (chi2util, dfutil, pUtil, isNormalUtil) = StatisticsCalculator.ChiSquareNormalityTest(checkoutUtils);
            Console.WriteLine($"   Хи-квадрат = {chi2util:F4}, df = {dfutil}, p-value = {pUtil:F4}");
            Console.WriteLine($"   Гипотеза о нормальности: {(isNormalUtil ? "ПРИНИМАЕТСЯ (p > 0.05)" : "ОТВЕРГАЕТСЯ (p ≤ 0.05)")}");
            Console.WriteLine($"   Среднее = {checkoutUtils.Average():P1}, Ст.откл = {StatisticsCalculator.StdDev(checkoutUtils):P3}");
            
            return (systemTimes, checkoutUtils);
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
        public (double[] autocorrelations, bool canUseContinuous) Task5_ContinuousRunTest(double veryLongDuration = 2000)
        {
            Console.WriteLine("\n" + new string('=', 70));
            Console.WriteLine("ЗАДАЧА 5: Проверка возможности постановки опыта с непрерывным прогоном");
            Console.WriteLine(new string('=', 70));
            
            var result = StatisticalAnalyzer.RunSingleLongRun(_baseConfig, veryLongDuration);
            var systemTimes = result.PerCustomerSystemTime.Select(p => p.Value).ToList();
            
            double acf1 = 0, acf5 = 0, acf10 = 0;
            bool canUseContinuous = false;
            
            if (systemTimes.Count >= 100)
            {
                // Проверяем автокорреляцию
                Console.WriteLine("\nАнализ автокорреляции:");
                acf1 = StatisticsCalculator.Autocorrelation(systemTimes, 1);
                acf5 = StatisticsCalculator.Autocorrelation(systemTimes, 5);
                acf10 = StatisticsCalculator.Autocorrelation(systemTimes, 10);
                
                Console.WriteLine($"  Лаг 1:  ACF = {acf1:F4} {(Math.Abs(acf1) > 0.1 ? "✗" : "✓")}");
                Console.WriteLine($"  Лаг 5:  ACF = {acf5:F4} {(Math.Abs(acf5) > 0.1 ? "✗" : "✓")}");
                Console.WriteLine($"  Лаг 10: ACF = {acf10:F4} {(Math.Abs(acf10) > 0.1 ? "✗" : "✓")}");
                
                // Критерий для непрерывного прогона
                canUseContinuous = Math.Abs(acf1) < 0.1 && Math.Abs(acf5) < 0.1;
                
                Console.WriteLine($"\nВЫВОД: {(canUseContinuous ? "МОЖНО" : "НЕЛЬЗЯ")} использовать непрерывный прогон");
                Console.WriteLine($"Основание: {(canUseContinuous ? "Автокорреляция незначима (|ACF| < 0.1)" : "Обнаружена значимая автокорреляция")}");
            }
            else
            {
                Console.WriteLine("Недостаточно данных для анализа автокорреляции.");
            }
            
            return (new[] { acf1, acf5, acf10 }, canUseContinuous);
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
            Console.WriteLine("=== ЛАБОРАТОРНАЯ РАБОТА 2: СТАТИСТИЧЕСКИЙ АНАЛИЗ ИМИТАЦИОННОЙ МОДЕЛИ ===");
            Console.WriteLine($"Конфигурация: Длительность={_baseConfig.SimulationDuration} мин, " +
                            $"Касс={_baseConfig.CheckoutCount}, Отделов={_baseConfig.DepartmentCount}");
            Console.WriteLine(new string('=', 70));
            
            var results = new Lab2Results
            {
                Config = _baseConfig
            };
            
            // Задача 1
            var (sysTimesNorm, checkoutUtilsNorm) = Task1_NormalityTest(30, 800);
            results.SystemTimesForNormality = sysTimesNorm;
            results.CheckoutUtilsForNormality = checkoutUtilsNorm;
            var (chi2sys, dfsys, pSys, isNormalSys) = StatisticsCalculator.ChiSquareNormalityTest(sysTimesNorm);
            results.SystemTimeStats = (chi2sys, dfsys, pSys, isNormalSys, 
                sysTimesNorm.Average(), StatisticsCalculator.StdDev(sysTimesNorm));
            var (chi2util, dfutil, pUtil, isNormalUtil) = StatisticsCalculator.ChiSquareNormalityTest(checkoutUtilsNorm);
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
            var (autocorrs, canUseContinuous) = Task5_ContinuousRunTest(1500);
            results.Autocorrelations = autocorrs;
            results.CanUseContinuous = canUseContinuous;
            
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
    private const string TemplateFileName = "C:\\Users\\ktylh\\OneDrive\\Рабочий стол\\WholesaleStoreSimulation\\FoodStoreSimulation\\lab3template.html";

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
  <h3><span class=""task-number"">1</span> Проверка нормальности (χ² — критерий)</h3>
  <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
    <div>
      <h4>Распределение времени в системе</h4>
      <canvas id=""normalitySysChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>χ²:</strong> {r.SystemTimeStats.chi2:F4}, <strong>df:</strong> {r.SystemTimeStats.df}, <strong>p:</strong> {r.SystemTimeStats.pValue:F4}</div>
        <div><strong>Вывод:</strong> {(r.SystemTimeStats.isNormal ? "Нормальность принята" : "Нормальность отвергнута")}</div>
        <div class=""muted"">Красная линия показывает распределение χ² для данной степени свободы</div>
      </div>
    </div>
    <div>
      <h4>Распределение загрузки касс</h4>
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
      <h4>Время в системе</h4>
      <canvas id=""ciSysChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>Mean:</strong> {r.SystemTimeCI.mean:F3} мин</div>
        <div><strong>95% CI:</strong> [{r.SystemTimeCI.lower:F3}, {r.SystemTimeCI.upper:F3}]</div>
        <div><strong>Полуширина:</strong> ±{r.SystemTimeCI.margin:F3} мин ({(r.SystemTimeCI.mean != 0 ? r.SystemTimeCI.margin / r.SystemTimeCI.mean * 100 : 0):F2}%)</div>
      </div>
    </div>
    <div>
      <h4>Загрузка касс</h4>
      <canvas id=""ciUtilChart""></canvas>
      <div class=""chart-stats"">
        <div><strong>Mean:</strong> {(r.UtilizationCI.mean*100):F2}%</div>
        <div><strong>95% CI:</strong> [{(r.UtilizationCI.lower*100):F2}%, {(r.UtilizationCI.upper*100):F2}%]</div>
        <div><strong>Полуширина:</strong> ±{(r.UtilizationCI.margin*100):F2}%</div>
      </div>
    </div>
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
        if (r.Autocorrelations == null) return "";

        return $@"
        <div class=""chart-container"">
          <h3><span class=""task-number"">5</span> Автокорреляция и тест на непрерывный прогон</h3>
          <div style=""display:grid;grid-template-columns:1fr 1fr;gap:12px;"">
            <div>
              <h4>Коэффициенты автокорреляции (lag 1..N)</h4>
              <canvas id=""acfChart""></canvas>
            </div>
            <div>
              <h4>Вывод</h4>
              <div class=""chart-stats"">
                <div><strong>Можно ли ставить непрерывный прогон:</strong> {(r.CanUseContinuous ? "Да" : "Нет")}</div>
                <div class=""muted"">Пояснение: проверка основана на величинах автокорреляции и их сравнении с критическим порогом (±0.1)</div>
              </div>
            </div>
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
  <h3><span class=""task-number"">6</span> Чустствительность откликов</h3>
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
  <div style=""margin-top:12px"">
    <h4>Итог</h4>
    <div class=""chart-stats"">
      <div>{conclusionSys}</div>
      <div class=""muted"">Рекомендация: для параметров с большим диапазоном изменения требуется более точная их настройка</div>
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
                mean = r.SystemTimeCI.mean,
                lower = r.SystemTimeCI.lower,
                upper = r.SystemTimeCI.upper,
                margin = r.SystemTimeCI.margin
            };
        
            var utilCiData = new
            {
                mean = r.UtilizationCI.mean * 100,
                lower = r.UtilizationCI.lower * 100,
                upper = r.UtilizationCI.upper * 100,
                margin = r.UtilizationCI.margin * 100
            };
        
            var sysCiJson = JsonSerializer.Serialize(sysCiData, JsOptions);
            var utilCiJson = JsonSerializer.Serialize(utilCiData, JsOptions);

            sb.AppendLine($"createCIChart('ciSysChart', {sysCiJson}, 'Время в системе (мин)', '#4A90E2');");
            sb.AppendLine($"createCIChart('ciUtilChart', {utilCiJson}, 'Загрузка касс (%)', '#50E3C2');");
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
            sb.AppendLine($"createTimeSeriesChart('transientSeriesChart', {ptsJson}, 'Время в системе (мин)');");
        }

        // Task5 ACF
        if (r.Autocorrelations != null && r.Autocorrelations.Length > 0)
        {
            var acfData = new List<object>();
            for (int i = 0; i < r.Autocorrelations.Length; i++)
            {
                acfData.Add(new { lag = i + 1, value = r.Autocorrelations[i] });
            }
            var acfJson = JsonSerializer.Serialize(acfData, JsOptions);
            sb.AppendLine($"createACFChart('acfChart', {acfJson});");
        }

        // Task6 sensitivity
        if (r.SensitivityResults != null && r.SensitivityResults.Count > 0)
        {
            var sensJson = JsonSerializer.Serialize(r.SensitivityResults, JsOptions);
            sb.AppendLine($"createSensitivityChart('sensitivitySysChart', {sensJson}, 'system');");
            sb.AppendLine($"createSensitivityChart('sensitivityUtilChart', {sensJson}, 'util');");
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
            
            // Find max frequency for chi-square line positioning
            const maxFreq = Math.max(...hist);
            const chiLineY = maxFreq * 0.9; // Position at 90% of max height
            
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
                        },
                        annotation: {
                            annotations: {
                                chiLine: {
                                    type: 'line',
                                    yMin: chiLineY,
                                    yMax: chiLineY,
                                    borderColor: '#D0021B',
                                    borderWidth: 2,
                                    label: {
                                        display: true,
                                        content: 'χ² = ' + chi2.toFixed(2) + ' (df=' + df + ')',
                                        position: 'end',
                                        backgroundColor: '#D0021B',
                                        color: 'white',
                                        padding: 4
                                    }
                                }
                            }
                        }
                    }
                }
            });
        } catch(e){ console.error('createNormalityChart', e); }
    }

    // CI chart: два столбца - среднее значение и диапазон CI с подписью границ
    function createCIChart(canvasId, ciData, label, color) {
        try {
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            
            const ctx = canvas.getContext('2d');
            
            new Chart(canvas, {
                type: 'bar',
                data: {
                    labels: ['Среднее значение', 'Диапазон CI'],
                    datasets: [{ 
                        label: label, 
                        data: [ciData.mean, ciData.upper - ciData.lower], 
                        backgroundColor: [color+'CC', '#F5A623CC'], 
                        borderColor: [color, '#F5A623'],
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
                                    if (context.dataIndex === 0) {
                                        return 'Mean: ' + ciData.mean.toFixed(3) + (label.includes('%') ? '%' : ' мин');
                                    } else {
                                        return 'Диапазон CI: ' + (ciData.upper - ciData.lower).toFixed(3) + (label.includes('%') ? '%' : ' мин') + 
                                               ' (от ' + ciData.lower.toFixed(2) + ' до ' + ciData.upper.toFixed(2) + ')';
                                    }
                                }
                            }
                        }
                    },
                    scales: { 
                        y: { 
                            beginAtZero: true,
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
                    id: 'ciRangeLabels',
                    afterDraw: function(chart) {
                        if (chart.data.datasets[0].data[1] > 0) {
                            const meta = chart.getDatasetMeta(0);
                            const bar = meta.data[1];
                            if (!bar) return;
                            
                            const ctx = chart.ctx;
                            const yScale = chart.scales.y;
                            
                            // Позиция для подписей
                            const x = bar.x;
                            const yTop = yScale.getPixelForValue(ciData.upper);
                            const yBottom = yScale.getPixelForValue(ciData.lower);
                            
                            ctx.save();
                            ctx.fillStyle = '#333';
                            ctx.font = '12px sans-serif';
                            ctx.textAlign = 'center';
                            
                            // Подпись верхней границы
                            ctx.fillText(ciData.upper.toFixed(2), x, yTop - 5);
                            // Подпись нижней границы
                            ctx.fillText(ciData.lower.toFixed(2), x, yBottom + 15);
                            
                            // Стрелка вверх
                            ctx.beginPath();
                            ctx.moveTo(x - 5, yTop + 5);
                            ctx.lineTo(x, yTop);
                            ctx.lineTo(x + 5, yTop + 5);
                            ctx.strokeStyle = '#333';
                            ctx.stroke();
                            
                            // Стрелка вниз
                            ctx.beginPath();
                            ctx.moveTo(x - 5, yBottom - 5);
                            ctx.lineTo(x, yBottom);
                            ctx.lineTo(x + 5, yBottom - 5);
                            ctx.stroke();
                            
                            ctx.restore();
                        }
                    }
                }]
            });
        } catch(e){ console.error('createCIChart', e); }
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
    function createTimeSeriesChart(canvasId, series, label) {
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
            new Chart(canvas, {
                type: 'scatter',
                data: { 
                    datasets: [{
                        label: label || 'Series', 
                        data: points, 
                        borderColor: '#2c5282',
                        backgroundColor: '#2c5282',
                        pointRadius: 4,
                        fill: false
                    }]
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
                }
            });
        } catch(e){ console.error('createTimeSeriesChart', e); }
    }

    // ACF chart
    function createACFChart(canvasId, acfArray) {
        try {
            const arr = ensureArray(acfArray);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            const labels = arr.map(item => 'Lag ' + item.lag);
            const values = arr.map(item => item.value);
            new Chart(canvas, {
                type: 'bar',
                data: { 
                    labels: labels, 
                    datasets: [{
                        label: 'ACF', 
                        data: values, 
                        backgroundColor: values.map(v => Math.abs(v) < 0.1 ? '#7ED321' : '#D0021B') 
                    }]
                },
                options: { 
                    responsive: true, 
                    scales: { 
                        y: { 
                            min: -1, 
                            max: 1, 
                            title: {
                                display: true,
                                text: 'ACF'
                            } 
                        } 
                    }, 
                    plugins: { 
                        legend: { 
                            display: false 
                        }
                    } 
                }
            });
        } catch(e){ console.error('createACFChart', e); }
    }

    // Sensitivity chart
    function createSensitivityChart(canvasId, sensArray, mode) {
        try {
            const arr = ensureArray(sensArray);
            const canvas = document.getElementById(canvasId);
            if (!canvas) return;
            // group by parameter name
            const groups = {};
            arr.forEach(it => {
                const p = it.parameter || 'param';
                const v = it.value || it.val || 0;
                if (!groups[p]) groups[p] = [];
                groups[p].push({ 
                    value: v, 
                    meanSystem: it.meanSystemTime || 0, 
                    meanUtil: it.meanUtilization || 0 
                });
            });
            const datasets = [];
            const palette = ['#4A90E2','#50E3C2','#F5A623','#D0021B','#7ED321','#3182CE','#8B5CF6'];
            let idx=0;
            for (const key in groups) {
                const sorted = groups[key].sort((a,b) => a.value - b.value);
                const data = sorted.map(x => ({
                    x: x.value,
                    y: mode === 'util' ? x.meanUtil * 100 : x.meanSystem
                }));
                datasets.push({ 
                    label: key, 
                    data: data, 
                    borderColor: palette[idx % palette.length], 
                    backgroundColor: palette[idx % palette.length]+'44',
                    fill: false,
                    tension: 0.2 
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
                                text: mode==='util' ? 'Загрузка (%)' : 'Время (мин)'
                            } 
                        } 
                    } 
                } 
            });
        } catch(e){ console.error('createSensitivityChart', e); }
    }
";
    }
}
}
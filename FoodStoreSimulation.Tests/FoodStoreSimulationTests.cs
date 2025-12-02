using FoodStoreSimulation;
using Xunit.Abstractions;

namespace FoodStoreSimulation.Tests
{
    public class SimulationComparisonTests
    {
        private readonly ITestOutputHelper _output;

        public SimulationComparisonTests(ITestOutputHelper output)
        {
            _output = output;
        }

        /// <summary>
        /// Сравнительный тест: Увеличение числа касс с 1 до 3.
        /// Гипотеза: Добавление касс должно значительно уменьшить очередь и время ожидания.
        /// </summary>
        [Fact(DisplayName = "1 -> 3 кассы: уменьшение очереди и времени ожидания")]
        public void AddingCheckouts_ShouldReduceQueueAndWaitTime()
        {
            // ARRANGE
            var cfgBase = new SimulatorConfig
            {
                MeanInterArrivalTime = 0.8, // Интенсивный поток
                CheckoutCount = 1, // <--- Всего 1 касса
                DepartmentCount = 4
            };

            var cfgImproved = new SimulatorConfig
            {
                MeanInterArrivalTime = 0.8,
                CheckoutCount = 3, // <--- Увеличиваем до 3 касс
                DepartmentCount = 4
            };

            // ACT
            var resultBase = RunSimulation(cfgBase);
            var resultImproved = RunSimulation(cfgImproved);

            _output.WriteLine($"1 Касса:   Очередь={resultBase.AverageCheckoutQueueLength:F2}, Ожидание={resultBase.AverageWaitingTime:F2}, Обслужено={resultBase.CustomersServed}");
            _output.WriteLine($"3 Кассы:   Очередь={resultImproved.AverageCheckoutQueueLength:F2}, Ожидание={resultImproved.AverageWaitingTime:F2}, Обслужено={resultImproved.CustomersServed}");

            // ASSERT
            Assert.True(resultImproved.AverageWaitingTime < resultBase.AverageWaitingTime, "Среднее время ожидания должно было уменьшиться.");
            Assert.True(resultImproved.AverageCheckoutQueueLength < resultBase.AverageCheckoutQueueLength, "Средняя длина очереди должна была уменьшиться.");
        }

        /// <summary>
        /// Сравнительный тест: Увеличение интенсивности потока клиентов.
        /// Гипотеза: Больше клиентов - больше нагрузка на кассы.
        /// </summary>
        [Fact(DisplayName = "Низкая vs Высокая нагрузка: ухудшение метрик касс")]
        public void HigherCustomerLoad_ShouldWorsenCheckoutMetrics()
        {
            // ARRANGE
            const int sharedSeed = 789;
            var cfgBase = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                MeanInterArrivalTime = 3.0, // <--- Низкая нагрузка
                CheckoutCount = 2,
                DepartmentCount = 4
            };
            var cfgStressed = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                MeanInterArrivalTime = 0.5, // <--- Высокая нагрузка
                CheckoutCount = 2,
                DepartmentCount = 4
            };

            // ACT
            var resultBase = RunSimulation(cfgBase);
            var resultStressed = RunSimulation(cfgStressed);

            _output.WriteLine("--- Сравнение: Низкая vs Высокая нагрузка ---");
            PrintComparison("Низкая ", resultBase);
            PrintComparison("Высокая", resultStressed);

            // ASSERT
            Assert.True(resultStressed.AverageWaitingTime > resultBase.AverageWaitingTime, "Время ожидания должно было увеличиться.");
            Assert.True(resultStressed.AverageCheckoutQueueLength > resultBase.AverageCheckoutQueueLength, "Длина очереди должна была увеличиться.");
            Assert.True(resultStressed.CheckoutUtilizations.Average() > resultBase.CheckoutUtilizations.Average(), "Загрузка касс должна была увеличиться.");
        }

        /// <summary>
        /// Сравнительный тест: Увеличение времени обслуживания в отделах.
        /// Гипотеза: Медленное обслуживание увеличивает общее время в магазине.
        /// </summary>
        [Fact(DisplayName = "Быстрое vs Медленное обслуживание в отделах")]
        public void SlowerDepartmentService_ShouldIncreaseSystemTime()
        {
            // ARRANGE
            const int sharedSeed = 101;
            var cfgBase = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                DepartmentServiceMin = 1.0,
                DepartmentServiceMax = 3.0, // <--- Быстрое обслуживание
                CheckoutCount = 2,
                DepartmentCount = 4
            };
            var cfgSlow = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                DepartmentServiceMin = 5.0,
                DepartmentServiceMax = 10.0, // <--- Медленное обслуживание
                CheckoutCount = 2,
                DepartmentCount = 4
            };

            // ACT
            var resultBase = RunSimulation(cfgBase);
            var resultSlow = RunSimulation(cfgSlow);

            _output.WriteLine("--- Сравнение: Обслуживание в отделах ---");
            PrintComparison("Быстрое", resultBase);
            PrintComparison("Медленное", resultSlow);

            // ASSERT
            Assert.True(resultSlow.AverageSystemTime > resultBase.AverageSystemTime, "Общее время в системе должно было вырасти.");
        }

        /// <summary>
        /// Сравнительный тест: Увеличение времени расчета на кассе.
        /// Гипотеза: Медленные кассиры создают "бутылочное горлышко".
        /// </summary>
        [Fact(DisplayName = "Быстрый vs Медленный расчет на кассе")]
        public void SlowerCheckout_ShouldCreateBottleneck()
        {
            // ARRANGE
            const int sharedSeed = 202;
            var cfgBase = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                CheckoutTimeMin = 0.5,
                CheckoutTimeMax = 1.5, // <--- Быстрые кассиры
                CheckoutCount = 2,
                DepartmentCount = 4
            };
            var cfgSlow = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                CheckoutTimeMin = 3.0,
                CheckoutTimeMax = 6.0, // <--- Медленные кассиры
                CheckoutCount = 2,
                DepartmentCount = 4
            };

            // ACT
            var resultBase = RunSimulation(cfgBase);
            var resultSlow = RunSimulation(cfgSlow);

            _output.WriteLine("--- Сравнение: Скорость расчета на кассе ---");
            PrintComparison("Быстрый расчет", resultBase);
            PrintComparison("Медленный расчет", resultSlow);

            // ASSERT
            Assert.True(resultSlow.AverageWaitingTime > resultBase.AverageWaitingTime, "Время ожидания должно было увеличиться.");
            Assert.True(resultSlow.AverageCheckoutQueueLength > resultBase.AverageCheckoutQueueLength, "Длина очереди должна была увеличиться.");
        }

        /// <summary>
        /// Сравнительный тест: Разное количество отделов.
        /// Гипотеза: Больше отделов - лучше распределение нагрузки.
        /// </summary>
        [Fact(DisplayName = "2 vs 4 отдела: распределение нагрузки")]
        public void MoreDepartments_ShouldDistributeLoad()
        {
            // ARRANGE
            const int sharedSeed = 303;
            var cfgBase = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                DepartmentCount = 2, // <--- Меньше отделов
                CheckoutCount = 2
            };
            var cfgMore = new SimulatorConfig
            {
                RandomSeed = sharedSeed,
                DepartmentCount = 4, // <--- Больше отделов
                CheckoutCount = 2
            };

            // ACT
            var resultBase = RunSimulation(cfgBase);
            var resultMore = RunSimulation(cfgMore);

            _output.WriteLine("--- Сравнение: Количество отделов ---");
            PrintComparison("2 отдела", resultBase);
            PrintComparison("4 отдела", resultMore);

            // ASSERT
            Assert.True(resultMore.AverageDepartmentQueueLength < resultBase.AverageDepartmentQueueLength, 
                "Очереди в отделах должны быть меньше при большем количестве отделов.");
        }

        /// <summary>
        /// Инвариант: время в системе >= время ожидания.
        /// </summary>
        [Fact(DisplayName = "Инвариант: Время в системе >= Время ожидания")]
        public void SystemTime_ShouldBeAtLeastWaitingTime()
        {
            var cfg = new SimulatorConfig
            {
                RandomSeed = 123,
                SimulationDuration = 240.0,
                MeanInterArrivalTime = 1.0,
                DepartmentCount = 4,
                CheckoutCount = 2
            };

            var res = RunSimulation(cfg);

            _output.WriteLine($"Система={res.AverageSystemTime:F2}, Ожидание={res.AverageWaitingTime:F2}");
            Assert.True(res.AverageSystemTime >= res.AverageWaitingTime - 1e-9, 
                "Время в системе не может быть меньше времени ожидания.");
        }

        /// <summary>
        /// Инвариант: обслужено <= прибыло.
        /// </summary>
        [Fact(DisplayName = "Инвариант: Обслужено <= Прибыло")]
        public void Served_CannotExceed_Arrived()
        {
            var cfg = new SimulatorConfig
            {
                RandomSeed = 222,
                SimulationDuration = 180.0,
                MeanInterArrivalTime = 0.5
            };

            var res = RunSimulation(cfg);

            _output.WriteLine($"Прибыло={res.CustomersArrived}, Обслужено={res.CustomersServed}");
            Assert.True(res.CustomersServed <= res.CustomersArrived, 
                "Количество обслуженных не может превышать количество прибывших.");
        }

        /// <summary>
        /// Граничный случай: нулевая длительность симуляции.
        /// </summary>
        [Fact(DisplayName = "Нулевая длительность -> нулевые метрики")]
        public void ZeroDuration_ShouldProduceZeroMetrics()
        {
            var cfg = new SimulatorConfig
            {
                RandomSeed = 555,
                SimulationDuration = 0.001, // Практически нулевая длительность
                MeanInterArrivalTime = 1.0,
                DepartmentCount = 4,
                CheckoutCount = 2
            };

            var res = RunSimulation(cfg);

            _output.WriteLine($"Прибыло={res.CustomersArrived}, Обслужено={res.CustomersServed}");
            Assert.Equal(0, res.CustomersArrived);
            Assert.Equal(0, res.CustomersServed);
            Assert.Equal(0.0, res.AverageCheckoutQueueLength, 3);
        }

        /// <summary>
        /// Тест на детерминизм: одинаковые сиды -> одинаковые результаты.
        /// </summary>
        [Fact(DisplayName = "Детерминизм: одинаковые сиды -> одинаковые результаты")]
        public void SameSeeds_ShouldProduceSameResults()
        {
            var cfg1 = new SimulatorConfig
            {
                RandomSeed = 999,
                SimulationDuration = 200.0,
                MeanInterArrivalTime = 1.5,
                DepartmentCount = 4,
                CheckoutCount = 2
            };

            var cfg2 = new SimulatorConfig
            {
                RandomSeed = 999, // Тот же сид
                SimulationDuration = 200.0,
                MeanInterArrivalTime = 1.5,
                DepartmentCount = 4,
                CheckoutCount = 2
            };

            // ACT
            var result1 = RunSimulation(cfg1);
            var result2 = RunSimulation(cfg2);

            // ASSERT
            Assert.Equal(result1.CustomersServed, result2.CustomersServed);
            Assert.Equal(result1.CustomersArrived, result2.CustomersArrived);
            Assert.Equal(result1.AverageWaitingTime, result2.AverageWaitingTime, 3);
        }

        /// <summary>
        /// Тест: все метрики неотрицательны.
        /// </summary>
        [Fact(DisplayName = "Все метрики неотрицательны")]
        public void AllMetrics_ShouldBeNonNegative()
        {
            var cfg = new SimulatorConfig
            {
                RandomSeed = 777,
                SimulationDuration = 300.0,
                MeanInterArrivalTime = 1.0,
                DepartmentCount = 4,
                CheckoutCount = 2
            };

            var res = RunSimulation(cfg);

            Assert.True(res.AverageWaitingTime >= 0);
            Assert.True(res.AverageSystemTime >= 0);
            Assert.True(res.AverageCheckoutQueueLength >= 0);
            Assert.True(res.AverageDepartmentQueueLength >= 0);
            Assert.True(res.CustomersServed >= 0);
            Assert.True(res.CustomersArrived >= 0);
        }

        /// <summary>
        /// Вспомогательный метод для запуска симуляции.
        /// </summary>
        private SimulationResult RunSimulation(SimulatorConfig cfg)
        {
            var simulator = new FoodStoreSimulator(cfg);
            simulator.Run();
            return simulator.GetResult();
        }

        /// <summary>
        /// Вспомогательный метод для вывода результатов.
        /// </summary>
        private void PrintComparison(string scenarioName, SimulationResult result)
        {
            _output.WriteLine(
                $"{scenarioName}: " +
                $"Ожидание={result.AverageWaitingTime:F2}, " +
                $"Система={result.AverageSystemTime:F2}, " +
                $"Очередь_кассы={result.AverageCheckoutQueueLength:F2}, " +
                $"Очередь_отделы={result.AverageDepartmentQueueLength:F2}, " +
                $"Загрузка_касс={result.CheckoutUtilizations.Average():P1}, " +
                $"Обслужено={result.CustomersServed}");
        }
    }
}
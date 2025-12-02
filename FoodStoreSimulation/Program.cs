using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FoodStoreSimulation
{
    // Event types for discrete event simulation
    public enum EventType
    {
        CustomerArrival,
        DepartmentServiceComplete,
        CheckoutComplete
    }

    // Simulation event
    public class SimulationEvent
    {
        public long Sequence { get; set; }
        public double Time { get; set; }
        public EventType Type { get; set; }
        public Customer Customer { get; set; }
        public Department Department { get; set; }
        public Checkout Checkout { get; set; }

        public override string ToString() => $"[{Time:0.##}] {Type} (Seq={Sequence})";
    }

    // Customer model
    public class Customer
    {
        public int Id { get; set; }
        public double ArrivalTime { get; set; }
        public List<Department> RequiredDepartments { get; set; } = new List<Department>();
        public Department CurrentDepartment { get; set; }
        public Checkout AssignedCheckout { get; set; }
        public double WaitStartTime { get; set; } = -1;
        public double ServiceStartTime { get; set; } = -1;
        public double DepartureTime { get; set; } = -1;
        public int DepartmentsVisited { get; set; } = 0;
    }

    // Department model
    public class Department
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public bool IsBusy { get; set; } = false;
        public Queue<Customer> WaitingCustomers { get; } = new Queue<Customer>();
        public Customer CurrentCustomer { get; set; }
        public int MaxQueueLength { get; set; } = 10;
        public int CustomersRejected { get; set; } = 0;
        
        public bool TryEnqueueCustomer(Customer customer)
        {
            if (WaitingCustomers.Count < MaxQueueLength)
            {
                WaitingCustomers.Enqueue(customer);
                return true; 
            }
            else
            {
                CustomersRejected++;
                return false; 
            }
        }
    }

    // Checkout model
    public class Checkout
    {
        public int Id { get; set; }
        public bool IsBusy { get; set; } = false;
        public Queue<Customer> WaitingCustomers { get; } = new Queue<Customer>();
        public Customer CurrentCustomer { get; set; }
        public double? BusySince { get; set; } = null;
        public int MaxQueueLength { get; set; } = 10;
        public int CustomersRejected { get; set; } = 0;
        public bool TryEnqueueCustomer(Customer customer)
        {
            if (WaitingCustomers.Count < MaxQueueLength)
            {
                WaitingCustomers.Enqueue(customer);
                return true;
            }
            else
            {
                CustomersRejected++;
                return false;
            }
        }
    }

    // Configuration container
    public class SimulatorConfig
    {
        // Общие параметры симуляции
        public double SimulationDuration { get; set; } = 480.0; // minutes
        public int RandomSeed { get; set; } = 42;
        
        // Неуправляемые параметры
        public double MeanInterArrivalTime { get; set; } = 5.0; 
        
        // Время обслуживания в отделах (Равномерное распределение)
        public double DepartmentServiceMin { get; set; } = 3.0;
        public double DepartmentServiceMax { get; set; } = 6.0;
        
        //Ограничение в очереди
        public int DepartmentMaxQueueLength { get; set; } = 10;
        public int CheckoutMaxQueueLength { get; set; } = 10;
        
        // Время расчета в кассе (Равномерное распределение)
        public double CheckoutTimeMin { get; set; } = 1.0;
        public double CheckoutTimeMax { get; set; } = 4.0;
        
        // Вероятности посещения отделов
        public double DairyProbability { get; set; } = 0.4;
        public double MeatProbability { get; set; } = 0.3;
        public double BakeryProbability { get; set; } = 0.3;
        public double VegetablesProbability { get; set; } = 0.5;
        
        // Управляемые параметры системы
        public int DepartmentCount { get; set; } = 4;
        public int CheckoutCount { get; set; } = 2;
    }
    
    // Структура для хранения точки "Время-Значение"
    public record TimeValuePoint(double Time, double Value);

    // Main simulator
    public class FoodStoreSimulator
    {
        private readonly SimulatorConfig _cfg;
        private readonly PriorityQueue<SimulationEvent, double> _eventQueue = new();
        private readonly List<Department> _departments = new();
        private readonly List<Checkout> _checkouts = new();
        private readonly Random _rng;

        private double _currentTime = 0.0;
        private int _nextCustomerId = 1;
        private long _nextEventSeq = 1;
        private bool _traceMode = false;

        // Метрики
        private int _customersArrived = 0;
        private int _customersServed = 0;
        private double _totalWaitingTime = 0.0;
        private double _totalSystemTime = 0.0;
        private double[] _checkoutBusyTime;
        private int _maxDepartmentQueueLength = 0;
        private int _maxCheckoutQueueLength = 0;
        
        // Интегральные метрики
        private double _integratedDepartmentQueueLength = 0.0;
        private double _integratedCheckoutQueueLength = 0.0;
        private double _lastEventTime = 0.0;

        // Списки для сбора данных
        private readonly List<TimeValuePoint> _departmentQueueHistory = new();
        private readonly List<TimeValuePoint> _checkoutQueueHistory = new();
        private readonly List<TimeValuePoint> _departmentServiceHistory = new();
        private readonly List<TimeValuePoint> _checkoutTimeHistory = new();
        private readonly List<TimeValuePoint> _interArrivalTimeHistory = new();
        private readonly List<TimeValuePoint> _departmentsPerCustomer = new();

        // Выходные метрики
        private readonly List<TimeValuePoint> _checkoutUtilizationHistory = new();
        private readonly List<TimeValuePoint> _customersServedHistory = new();
        private readonly List<TimeValuePoint> _perCustomerSystemTime = new();
        private readonly List<TimeValuePoint> _perCustomerWaitingTime = new();
        
        private int _customersRejected = 0;
        private readonly Dictionary<string, int> _rejectionReasons = new();
        private int _departmentRejections = 0;
        private int _checkoutRejections = 0;

        public FoodStoreSimulator(SimulatorConfig? cfg = null, bool trace = false)
        {
            _cfg = cfg ?? new SimulatorConfig();
            _traceMode = trace;
            _rng = new Random(_cfg.RandomSeed);
            _checkoutBusyTime = new double[_cfg.CheckoutCount];

            // Инициализация отделов
            var departmentNames = new[] { "Молочный", "Мясной", "Хлебный", "Овощной" };
            for (int i = 0; i < _cfg.DepartmentCount; i++)
            {
                _departments.Add(new Department { 
                    Id = i + 1, 
                    Name = departmentNames[i],
                    MaxQueueLength = _cfg.DepartmentMaxQueueLength
                });
            }

            // Инициализация касс
            for (int i = 0; i < _cfg.CheckoutCount; i++)
            {
                _checkouts.Add(new Checkout { 
                    Id = i + 1,
                    MaxQueueLength = _cfg.CheckoutMaxQueueLength 
                });
            }
        }
        
        private double Uniform(double min, double max) => min + _rng.NextDouble() * (max - min);

        // Public: run single replication
        public void Run()
        {
            // Начальные точки для графиков
            _departmentQueueHistory.Add(new TimeValuePoint(0, 0));
            _checkoutQueueHistory.Add(new TimeValuePoint(0, 0));
            _checkoutUtilizationHistory.Add(new TimeValuePoint(0, 0));
            _customersServedHistory.Add(new TimeValuePoint(0, 0));

            // initial arrival
            ScheduleEvent(new SimulationEvent
            {
                Time = Exponential(_cfg.MeanInterArrivalTime),
                Type = EventType.CustomerArrival
            });

            while (_eventQueue.TryPeek(out var nextEvent, out _) && nextEvent.Time <= _cfg.SimulationDuration)
            {
                var evt = _eventQueue.Dequeue();
                
                // Обновляем интегральные метрики
                double timeSinceLastEvent = evt.Time - _lastEventTime;
                _integratedDepartmentQueueLength += GetTotalDepartmentQueueLength() * timeSinceLastEvent;
                _integratedCheckoutQueueLength += GetTotalCheckoutQueueLength() * timeSinceLastEvent;
                
                // Запись состояния до события
                if (_departmentQueueHistory.Last().Time < evt.Time)
                {
                    _departmentQueueHistory.Add(new TimeValuePoint(evt.Time, GetTotalDepartmentQueueLength()));
                }
                if (_checkoutQueueHistory.Last().Time < evt.Time)
                {
                    _checkoutQueueHistory.Add(new TimeValuePoint(evt.Time, GetTotalCheckoutQueueLength()));
                }
                
                var busyCheckouts = _checkouts.Count(c => c.IsBusy);
                if (_checkoutUtilizationHistory.Last().Time < evt.Time)
                {
                    _checkoutUtilizationHistory.Add(new TimeValuePoint(evt.Time, 
                        _cfg.CheckoutCount > 0 ? busyCheckouts / (double)_cfg.CheckoutCount : 0.0));
                }

                _currentTime = evt.Time;
                _lastEventTime = _currentTime;

                if (_traceMode)
                {
                    Console.WriteLine($"Time {_currentTime:0.##}: Processing {evt.Type} for Customer:{evt.Customer?.Id}, Department:{evt.Department?.Id}");
                }

                switch (evt.Type)
                {
                    case EventType.CustomerArrival:
                        HandleCustomerArrival();
                        break;
                    case EventType.DepartmentServiceComplete:
                        HandleDepartmentServiceComplete(evt.Customer, evt.Department);
                        break;
                    case EventType.CheckoutComplete:
                        HandleCheckoutComplete(evt.Customer, evt.Checkout);
                        break;
                }
                
                // Запись состояния после события
                _departmentQueueHistory.Add(new TimeValuePoint(_currentTime, GetTotalDepartmentQueueLength()));
                _checkoutQueueHistory.Add(new TimeValuePoint(_currentTime, GetTotalCheckoutQueueLength()));
                
                _maxDepartmentQueueLength = Math.Max(_maxDepartmentQueueLength, GetTotalDepartmentQueueLength());
                _maxCheckoutQueueLength = Math.Max(_maxCheckoutQueueLength, GetTotalCheckoutQueueLength());
            }

            FinalizeBusyTimesAtSimulationEnd();
        }

        private void HandleCustomerArrival()
        {
            _customersArrived++;
            var customer = new Customer { Id = _nextCustomerId++, ArrivalTime = _currentTime };

            if (_traceMode) Console.WriteLine($"  Customer {customer.Id} arrived.");

            // Определяем, какие отделы посетит покупатель
            DetermineRequiredDepartments(customer);
            _departmentsPerCustomer.Add(new TimeValuePoint(_currentTime, customer.RequiredDepartments.Count));

            if (_traceMode)
            {
                Console.WriteLine($"  Customer {customer.Id} needs departments: {string.Join(", ", customer.RequiredDepartments.Select(d => d.Name))}");
            }

            // Начинаем обслуживание в первом отделе
            if (customer.RequiredDepartments.Count > 0)
            {
                StartDepartmentService(customer, customer.RequiredDepartments[0]);
            }
            else
            {
                // Если не нужны отделы, сразу идем в кассу
                SendToCheckout(customer);
            }
            
            // Следующее прибытие
            double interArrival = Exponential(_cfg.MeanInterArrivalTime);
            _interArrivalTimeHistory.Add(new TimeValuePoint(_currentTime, interArrival));
            double nextArrival = _currentTime + interArrival;
            
            if (nextArrival <= _cfg.SimulationDuration)
            {
                ScheduleEvent(new SimulationEvent
                {
                    Time = nextArrival,
                    Type = EventType.CustomerArrival
                });
            }
        }

        private void DetermineRequiredDepartments(Customer customer)
        {
            // Только если отделы существуют
            if (_departments.Count == 0) return;

            // Молочный (индекс 0) — если есть
            if (_departments.Count >= 1 && _rng.NextDouble() < _cfg.DairyProbability)
                customer.RequiredDepartments.Add(_departments[0]);

            // Мясной (индекс 1)
            if (_departments.Count >= 2 && _rng.NextDouble() < _cfg.MeatProbability)
                customer.RequiredDepartments.Add(_departments[1]);

            // Хлебный (индекс 2)
            if (_departments.Count >= 3 && _rng.NextDouble() < _cfg.BakeryProbability)
                customer.RequiredDepartments.Add(_departments[2]);

            // Овощной (индекс 3)
            if (_departments.Count >= 4 && _rng.NextDouble() < _cfg.VegetablesProbability)
                customer.RequiredDepartments.Add(_departments[3]);
        }

        private void StartDepartmentService(Customer customer, Department department)
        {
            customer.CurrentDepartment = department;
            customer.WaitStartTime = _currentTime;

            if (!department.IsBusy)
            {
                // Начинаем обслуживание сразу
                department.IsBusy = true;
                department.CurrentCustomer = customer;
                customer.ServiceStartTime = _currentTime;
                _totalWaitingTime += (_currentTime - customer.WaitStartTime);

                double serviceTime = Uniform(_cfg.DepartmentServiceMin, _cfg.DepartmentServiceMax);
                _departmentServiceHistory.Add(new TimeValuePoint(_currentTime, serviceTime));

                if (_traceMode)
                {
                    Console.WriteLine($"  Customer {customer.Id} starts service at {department.Name} (will take {serviceTime:0.##} min)");
                }

                ScheduleEvent(new SimulationEvent
                {
                    Time = _currentTime + serviceTime,
                    Type = EventType.DepartmentServiceComplete,
                    Customer = customer,
                    Department = department
                });
            }
            else
            {
                // Становимся в очередь
                if (department.TryEnqueueCustomer(customer))
                {
                    if (_traceMode)
                    {
                        Console.WriteLine($"  Customer {customer.Id} waiting at {department.Name} (queue: {department.WaitingCustomers.Count}/{department.MaxQueueLength})");
                    }
                }
                else
                {
                    // Очередь переполнена - покупатель уходит
                    HandleCustomerRejection(customer, $"Department {department.Name} queue full");
                }
            }
        }
        
        private void HandleCustomerRejection(Customer customer, string reason)
        {
            customer.DepartureTime = _currentTime;
            _customersRejected++;
            _rejectionReasons[reason] = _rejectionReasons.GetValueOrDefault(reason, 0) + 1;
        
            // Статистика по типам отказов
            if (reason.Contains("Department"))
                _departmentRejections++;
            else if (reason.Contains("checkout") || reason.Contains("Checkout"))
                _checkoutRejections++;
        
            // Трассировка отказа
            if (_traceMode)
            {
                Console.WriteLine($"  ✗ Customer {customer.Id} REJECTED - {reason}. " +
                                  $"Total rejected: {_customersRejected}");
            }
        }
        
        private void HandleDepartmentServiceComplete(Customer customer, Department department)
        {
            if (_traceMode)
            {
                Console.WriteLine($"  Customer {customer.Id} finished at {department.Name}");
            }

            department.IsBusy = false;
            department.CurrentCustomer = null;
            customer.DepartmentsVisited++;

            // Обслуживаем следующего покупателя в этом отделе, если есть
            if (department.WaitingCustomers.Count > 0)
            {
                var nextCustomer = department.WaitingCustomers.Dequeue();
                StartDepartmentService(nextCustomer, department);
            }

            // Определяем следующий шаг для текущего покупателя
            if (customer.DepartmentsVisited < customer.RequiredDepartments.Count)
            {
                // Идем в следующий отдел
                var nextDepartment = customer.RequiredDepartments[customer.DepartmentsVisited];
                StartDepartmentService(customer, nextDepartment);
            }
            else
            {
                // Все отделы посещены - идем в кассу
                SendToCheckout(customer);
            }
        }

        private void SendToCheckout(Customer customer)
        {
            customer.WaitStartTime = _currentTime;

            // Выбираем кассу с наименьшей очередью
            var availableCheckouts = _checkouts
                .Where(c => c.WaitingCustomers.Count < c.MaxQueueLength) // Фильтр по ограничению
                .OrderBy(c => c.WaitingCustomers.Count)
                .ThenBy(c => c.Id)
                .ToList();

            if (availableCheckouts.Any())
            {
                var checkout = availableCheckouts.First();
        
                // Используем метод с проверкой ограничения
                if (checkout.TryEnqueueCustomer(customer))
                {
                    if (_traceMode)
                    {
                        Console.WriteLine($"  Customer {customer.Id} goes to checkout {checkout.Id} " +
                                          $"(queue: {checkout.WaitingCustomers.Count}/{checkout.MaxQueueLength})");
                    }

                    if (!checkout.IsBusy)
                    {
                        StartCheckoutService(checkout);
                    }
                }
            }
            else
            {
                // ВСЕ КАССЫ ПЕРЕПОЛНЕНЫ - отказ
                HandleCustomerRejection(customer, "All checkouts queues full");
            }
        }

        private void StartCheckoutService(Checkout checkout)
        {
            if (checkout.WaitingCustomers.Count == 0) return;

            checkout.IsBusy = true;
            checkout.BusySince = _currentTime;

            var customer = checkout.WaitingCustomers.Dequeue();
            checkout.CurrentCustomer = customer;
            customer.AssignedCheckout = checkout;
            customer.ServiceStartTime = _currentTime;
            _totalWaitingTime += (_currentTime - customer.WaitStartTime);

            double checkoutTime = Uniform(_cfg.CheckoutTimeMin, _cfg.CheckoutTimeMax);
            _checkoutTimeHistory.Add(new TimeValuePoint(_currentTime, checkoutTime));

            if (_traceMode)
            {
                Console.WriteLine($"  Checkout {checkout.Id} starts serving Customer {customer.Id} (will take {checkoutTime:0.##} min)");
            }

            ScheduleEvent(new SimulationEvent
            {
                Time = _currentTime + checkoutTime,
                Type = EventType.CheckoutComplete,
                Customer = customer,
                Checkout = checkout
            });
        }

        private void HandleCheckoutComplete(Customer customer, Checkout checkout)
        {
            customer.DepartureTime = _currentTime;
            _customersServed++;
            _totalSystemTime += (customer.DepartureTime - customer.ArrivalTime);

            if (_traceMode)
            {
                Console.WriteLine($"  Customer {customer.Id} checked out at {_currentTime:0.##}.");
            }

            // Учет метрик
            double systemTime = customer.DepartureTime - customer.ArrivalTime;
            double waitingTime = customer.ServiceStartTime - customer.WaitStartTime;
            _perCustomerSystemTime.Add(new TimeValuePoint(_currentTime, systemTime));
            _perCustomerWaitingTime.Add(new TimeValuePoint(_currentTime, waitingTime));
            _customersServedHistory.Add(new TimeValuePoint(_currentTime, _customersServed));

            // Освобождаем кассу
            checkout.IsBusy = false;
            checkout.CurrentCustomer = null;

            // Учет времени занятости кассы
            if (checkout.BusySince.HasValue)
            {
                double busyDuration = _currentTime - checkout.BusySince.Value;
                _checkoutBusyTime[checkout.Id - 1] += busyDuration;
                checkout.BusySince = null;
            }

            // Обслуживаем следующего покупателя в этой кассе
            if (checkout.WaitingCustomers.Count > 0)
            {
                StartCheckoutService(checkout);
            }

            // Обновляем историю загрузки касс
            var busyCheckouts = _checkouts.Count(c => c.IsBusy);
            _checkoutUtilizationHistory.Add(new TimeValuePoint(_currentTime, 
                _cfg.CheckoutCount > 0 ? busyCheckouts / (double)_cfg.CheckoutCount : 0.0));
        }

        private void FinalizeBusyTimesAtSimulationEnd()
        {
            // Досчитываем интегралы до конца симуляции
            if (_lastEventTime < _cfg.SimulationDuration)
            {
                _integratedDepartmentQueueLength += GetTotalDepartmentQueueLength() * (_cfg.SimulationDuration - _lastEventTime);
                _integratedCheckoutQueueLength += GetTotalCheckoutQueueLength() * (_cfg.SimulationDuration - _lastEventTime);
                
                _departmentQueueHistory.Add(new TimeValuePoint(_cfg.SimulationDuration, GetTotalDepartmentQueueLength()));
                _checkoutQueueHistory.Add(new TimeValuePoint(_cfg.SimulationDuration, GetTotalCheckoutQueueLength()));
            }

            // Досчитываем время занятости касс
            foreach (var checkout in _checkouts)
            {
                if (checkout.BusySince.HasValue)
                {
                    _checkoutBusyTime[checkout.Id - 1] += (_cfg.SimulationDuration - checkout.BusySince.Value);
                    checkout.BusySince = null;
                }
            }

            // Финальные точки истории
            var busyCheckouts = _checkouts.Count(c => c.IsBusy);
            _checkoutUtilizationHistory.Add(new TimeValuePoint(_cfg.SimulationDuration, 
                _cfg.CheckoutCount > 0 ? busyCheckouts / (double)_cfg.CheckoutCount : 0.0));
            _customersServedHistory.Add(new TimeValuePoint(_cfg.SimulationDuration, _customersServed));
        }

        // Вспомогательные методы
        private int GetTotalDepartmentQueueLength() => _departments.Sum(d => d.WaitingCustomers.Count);
        private int GetTotalCheckoutQueueLength() => _checkouts.Sum(c => c.WaitingCustomers.Count);

        private void ScheduleEvent(SimulationEvent evt)
        {
            evt.Sequence = _nextEventSeq++;
            var priority = evt.Time + evt.Sequence * 1e-9;
            _eventQueue.Enqueue(evt, priority);
        }

        private double Exponential(double mean)
        {
            var u = _rng.NextDouble();
            return -mean * Math.Log(1.0 - u);
        }

        // Results & metrics
        public SimulationResult GetResult() 
            => new()
        {
            CustomersArrived = _customersArrived,
            CustomersServed = _customersServed,
            AverageDepartmentQueueLength = _cfg.SimulationDuration > 0 ? _integratedDepartmentQueueLength / _cfg.SimulationDuration : 0.0,
            AverageCheckoutQueueLength = _cfg.SimulationDuration > 0 ? _integratedCheckoutQueueLength / _cfg.SimulationDuration : 0.0,
            MaxDepartmentQueueLength = _maxDepartmentQueueLength,
            MaxCheckoutQueueLength = _maxCheckoutQueueLength,
            AverageWaitingTime = _customersServed > 0 ? _totalWaitingTime / _customersServed : 0.0,
            AverageSystemTime = _customersServed > 0 ? _totalSystemTime / _customersServed : 0.0,
            CheckoutUtilizations = _checkoutBusyTime.Select(b => b / _cfg.SimulationDuration).ToArray(),
            
            /*CustomersRejected = _customersRejected,
            RejectionRate = _customersArrived > 0 ? (double)_customersRejected / _customersArrived : 0,
            TotalDepartmentRejections = _departmentRejections,
            TotalCheckoutRejections = _checkoutRejections,
            RejectionReasons = new Dictionary<string, int>(_rejectionReasons),
    
            // Дополнительно: статистика отказов по отдельным отделам/кассам
            DepartmentRejections = _departments.ToDictionary(d => d.Name, d => d.CustomersRejected),
            CheckoutRejections = _checkouts.ToDictionary(c => c.Id.ToString(), c => c.CustomersRejected),*/
            
            
            // Данные для графиков
            DepartmentQueueHistory = _departmentQueueHistory,
            CheckoutQueueHistory = _checkoutQueueHistory,
            DepartmentServiceHistory = _departmentServiceHistory,
            CheckoutTimeHistory = _checkoutTimeHistory,
            InterArrivalTimeHistory = _interArrivalTimeHistory,
            DepartmentsPerCustomer = _departmentsPerCustomer,
            
            // Выходные метрики
            CheckoutUtilizationHistory = _checkoutUtilizationHistory,
            CustomersServedHistory = _customersServedHistory,
            PerCustomerSystemTime = _perCustomerSystemTime,
            PerCustomerWaitingTime = _perCustomerWaitingTime
        };

        // Static method to run replications
        public static AggregatedResult VerifyWithReplications(SimulatorConfig cfg, int replications = 10, bool trace = false)
        {
            var results = new List<SimulationResult>();

            for (int i = 0; i < replications; i++)
            {
                var cfgCopy = JsonSerializer.Deserialize<SimulatorConfig>(JsonSerializer.Serialize(cfg));
                cfgCopy!.RandomSeed = cfg.RandomSeed + i;
                
                var sim = new FoodStoreSimulator(cfgCopy, trace);
                sim.Run();
                var res = sim.GetResult();
                results.Add(res);

                if (!trace)
                {
                    Console.WriteLine($"Replication {i + 1}: Served={res.CustomersServed}, AvgWait={res.AverageWaitingTime:0.##}, AvgSys={res.AverageSystemTime:0.##}, AvgUtil={res.CheckoutUtilizations.Average():0.##}");
                }
            }

            return new AggregatedResult(results);
        }
    }

    // Results DTOs
    public class SimulationResult
    {
        public int CustomersArrived { get; set; }
        public int CustomersServed { get; set; }
        public double AverageDepartmentQueueLength { get; set; }
        public double AverageCheckoutQueueLength { get; set; }
        public int MaxDepartmentQueueLength { get; set; }
        public int MaxCheckoutQueueLength { get; set; }
        public double AverageWaitingTime { get; set; }
        public double AverageSystemTime { get; set; }
        public double[] CheckoutUtilizations { get; set; }
        
        // Данные для графиков
        public List<TimeValuePoint> DepartmentQueueHistory { get; set; } = new();
        public List<TimeValuePoint> CheckoutQueueHistory { get; set; } = new();
        public List<TimeValuePoint> DepartmentServiceHistory { get; set; } = new();
        public List<TimeValuePoint> CheckoutTimeHistory { get; set; } = new();
        public List<TimeValuePoint> InterArrivalTimeHistory { get; set; } = new();
        public List<TimeValuePoint> DepartmentsPerCustomer { get; set; } = new();

        // Выходные метрики
        public List<TimeValuePoint> CheckoutUtilizationHistory { get; set; } = new();
        public List<TimeValuePoint> CustomersServedHistory { get; set; } = new();
        public List<TimeValuePoint> PerCustomerSystemTime { get; set; } = new();
        public List<TimeValuePoint> PerCustomerWaitingTime { get; set; } = new();
    }

    public class AggregatedResult
    {
        public double MeanCustomersServed { get; set; }
        public double StdDevCustomersServed { get; set; }
        public double MeanAvgWait { get; set; }
        public double StdDevAvgWait { get; set; }
        public double MeanAvgSystem { get; set; }
        public double StdDevAvgSystem { get; set; }
        public double MeanAvgUtil { get; set; }
        public double StdDevAvgUtil { get; set; }
        public double MeanAvgDepartmentQueue { get; set; }
        public double StdDevAvgDepartmentQueue { get; set; }
        public double MeanAvgCheckoutQueue { get; set; }
        public double StdDevAvgCheckoutQueue { get; set; }
        public List<SimulationResult> ReplicationResults { get; set; } = new();
        
        public AggregatedResult(List<SimulationResult> results)
        {
            ReplicationResults = results;
            MeanCustomersServed = results.Average(r => r.CustomersServed);
            StdDevCustomersServed = StdDev(results.Select(r => (double)r.CustomersServed));
            MeanAvgDepartmentQueue = results.Average(r => r.AverageDepartmentQueueLength);
            StdDevAvgDepartmentQueue = StdDev(results.Select(r => r.AverageDepartmentQueueLength));
            MeanAvgCheckoutQueue = results.Average(r => r.AverageCheckoutQueueLength);
            StdDevAvgCheckoutQueue = StdDev(results.Select(r => r.AverageCheckoutQueueLength));
            MeanAvgSystem = results.Average(r => r.AverageSystemTime);
            StdDevAvgSystem = StdDev(results.Select(r => r.AverageSystemTime));
            MeanAvgWait = results.Average(r => r.AverageWaitingTime);
            StdDevAvgWait = StdDev(results.Select(r => r.AverageWaitingTime));
            MeanAvgUtil = results.Average(r => r.CheckoutUtilizations.Average());
            StdDevAvgUtil = StdDev(results.Select(r => r.CheckoutUtilizations.Average()));
        }

        public AggregatedResult() {}
        
        private static double StdDev(IEnumerable<double> values)
        {
            var valueList = values.ToList();
            if (valueList.Count < 2) return 0.0;
            var avg = valueList.Average();
            return Math.Sqrt(valueList.Sum(v => Math.Pow(v - avg, 2)) / (valueList.Count - 1));
        }
    }
    
    // Блок визуализации
    // Блок визуализации в синих тонах
public class ChartGenerator
{
    public static void GenerateHtmlReport(SimulationResult singleResult, AggregatedResult aggregatedResult, string fileName = "food_store_results.html")
    {
        var html = GenerateHtmlContent(singleResult, aggregatedResult);
        var fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
        File.WriteAllText(fullPath, html, Encoding.UTF8);
        Console.WriteLine($"\nHTML отчет успешно сгенерирован: {fullPath}");
    }
    
    private static string SerializeTimeValuePoints(List<TimeValuePoint> data, CultureInfo culture)
    {
        if (data == null || !data.Any()) return "[]";
        var points = data.Select(d => $"{{x: {d.Time.ToString("F2", culture)}, y: {d.Value.ToString("F2", culture)}}}");
        return "[" + string.Join(",", points) + "]";
    }

    
    private static List<TimeValuePoint> CalculateMovingAverage(List<TimeValuePoint> data, int windowSize)
    {
        if (data == null || data.Count == 0 || windowSize <= 0) 
            return new List<TimeValuePoint>();

        var result = new List<TimeValuePoint>();
        var windowValues = new Queue<double>();
        double sum = 0;

        foreach (var point in data)
        {
            windowValues.Enqueue(point.Value);
            sum += point.Value;

            if (windowValues.Count > windowSize)
            {
                sum -= windowValues.Dequeue();
            }

            result.Add(new TimeValuePoint(point.Time, sum / windowValues.Count));
        }
        return result;
    }

    private static string GenerateHtmlContent(SimulationResult single, AggregatedResult aggregated)
    {
        var culture = CultureInfo.InvariantCulture;
        
        // Данные для графиков
        var deptQueueData = SerializeTimeValuePoints(single.DepartmentQueueHistory, culture);
        var checkoutQueueData = SerializeTimeValuePoints(single.CheckoutQueueHistory, culture);
        var deptServiceData = SerializeTimeValuePoints(single.DepartmentServiceHistory, culture);
        var checkoutTimeData = SerializeTimeValuePoints(single.CheckoutTimeHistory, culture);
        var interArrivalData = SerializeTimeValuePoints(single.InterArrivalTimeHistory, culture);
        var deptPerCustData = SerializeTimeValuePoints(single.DepartmentsPerCustomer, culture);
        
        var servedHistoryData = SerializeTimeValuePoints(single.CustomersServedHistory, culture);
        var perCustSystemData = SerializeTimeValuePoints(single.PerCustomerSystemTime, culture);
        var perCustWaitData = SerializeTimeValuePoints(single.PerCustomerWaitingTime, culture);
        var checkoutUtilData = SerializeTimeValuePoints(single.CheckoutUtilizationHistory, culture);

        // Скользящие средние
        var deptQueueMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.DepartmentQueueHistory, 50), culture);
        var checkoutQueueMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.CheckoutQueueHistory, 50), culture);
        var deptServiceMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.DepartmentServiceHistory, 20), culture);
        var checkoutTimeMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.CheckoutTimeHistory, 20), culture);
        var checkoutUtilMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.CheckoutUtilizationHistory, 50), culture);
        var perCustSystemMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.PerCustomerSystemTime, 20), culture);
        var perCustWaitMaJson = SerializeTimeValuePoints(CalculateMovingAverage(single.PerCustomerWaitingTime, 20), culture);

        var replicationData = string.Join(",", aggregated.ReplicationResults.Select((res, i) => 
            $$"""
              {
                              'rep': {{i + 1}}, 'served': {{res.CustomersServed}}, 
                              'deptQueue': {{res.AverageDepartmentQueueLength.ToString("F2", culture)}},
                              'checkoutQueue': {{res.AverageCheckoutQueueLength.ToString("F2", culture)}},
                              'system': {{res.AverageSystemTime.ToString("F2", culture)}}, 
                              'wait': {{res.AverageWaitingTime.ToString("F2", culture)}},
                              'util': {{(res.CheckoutUtilizations.Average() * 100).ToString("F1", culture)}}
                          }
              """));

        return $$"""
                 <!DOCTYPE html>
                 <html lang="ru">
                 <head>
                     <meta charset="UTF-8">
                     <title>Результаты симуляции продовольственного магазина</title>
                     <script src="https://cdn.jsdelivr.net/npm/chart.js"></script>
                     <script src="https://cdn.jsdelivr.net/npm/chartjs-plugin-zoom@2.1.1/dist/chartjs-plugin-zoom.min.js"></script>
                     <style>
                         body { font-family: 'Segoe UI', sans-serif; margin: 0; padding: 20px; background: #f8fbff; }
                         .container { max-width: 1800px; margin: auto; background: white; border-radius: 20px; padding: 30px; box-shadow: 0 10px 30px rgba(0,0,0,0.1); }
                         h1, h2 { text-align: center; color: #2c3e50; }
                         h2 { margin-top: 50px; border-top: 1px solid #e1f0ff; padding-top: 30px; }
                         .grid-container { display: grid; grid-template-columns: repeat(auto-fit, minmax(350px, 1fr)); gap: 25px; margin-bottom: 40px; }
                         .stat-item, .chart-container { background: #fff; padding: 25px; border-radius: 15px; box-shadow: 0 5px 15px rgba(0,0,0,0.05); text-align: center; border: 1px solid #e1f0ff; }
                         .stat-item h4, .chart-container h3 { margin: 0 0 15px; color: #2c5282; }
                         .stat-value { font-size: 2.2em; font-weight: bold; color: #2b6cb0; }
                         .stat-deviation { font-size: 0.9em; color: #4a5568; margin-top: 5px; }
                         canvas { max-height: 480px; width: 100% !important; }
                     </style>
                 </head>
                 <body>
                     <div class="container">
                         <h1>Результаты симуляции продовольственного магазина</h1>
                         
                         <h2>Распределения (случайные величины)</h2>

                         <div class="grid-container">
                             <div class="chart-container"><h3>Время обслуживания в отделах</h3><canvas id="deptServiceChart"></canvas></div>
                             <div class="chart-container"><h3>Время расчета в кассе</h3><canvas id="checkoutTimeChart"></canvas></div>
                         </div>
                         
                         <div class="grid-container">
                             <div class="chart-container"><h3>Интервал между прибытием</h3><canvas id="interArrivalChart"></canvas></div>
                             <div class="chart-container"><h3>Кол-во отделов на покупателя</h3><canvas id="deptPerCustomerChart"></canvas></div>
                         </div>

                         <h2>Отклики (показатели системы)</h2>

                         <div class="grid-container">
                             <div class="chart-container"><h3>Длина очереди в отделах</h3><canvas id="deptQueueChart"></canvas></div>
                             <div class="chart-container"><h3>Длина очереди в кассах</h3><canvas id="checkoutQueueChart"></canvas></div>
                         </div>
                         
                         <div class="grid-container">
                             <div class="chart-container"><h3>Всего обслужено покупателей</h3><canvas id="servedHistoryChart"></canvas></div>
                             <div class="chart-container"><h3>Загрузка касс</h3><canvas id="checkoutUtilChart"></canvas></div>
                         </div>

                         <div class="grid-container">
                             <div class="chart-container"><h3>Время в системе (по клиентам)</h3><canvas id="perCustomerSystemChart"></canvas></div>
                             <div class="chart-container"><h3>Время ожидания (по клиентам)</h3><canvas id="perCustomerWaitChart"></canvas></div>
                         </div>

                         <h2>Статистический анализ по {{aggregated.ReplicationResults.Count}} репликациям</h2>
                         <div class="grid-container">
                             <div class="stat-item"><h4>Среднее кол-во обслуженных</h4><div class="stat-value">{{aggregated.MeanCustomersServed.ToString("F1")}}</div><div class="stat-deviation">Ст. откл: {{aggregated.StdDevCustomersServed.ToString("F1")}}</div></div>
                             <div class="stat-item"><h4>Средняя очередь в отделах</h4><div class="stat-value">{{aggregated.MeanAvgDepartmentQueue.ToString("F2")}}</div><div class="stat-deviation">Ст. откл: {{aggregated.StdDevAvgDepartmentQueue.ToString("F2")}}</div></div>
                             <div class="stat-item"><h4>Средняя очередь в кассах</h4><div class="stat-value">{{aggregated.MeanAvgCheckoutQueue.ToString("F2")}}</div><div class="stat-deviation">Ст. откл: {{aggregated.StdDevAvgCheckoutQueue.ToString("F2")}}</div></div>
                             <div class="stat-item"><h4>Среднее время в магазине</h4><div class="stat-value">{{aggregated.MeanAvgSystem.ToString("F2")}} мин</div><div class="stat-deviation">Ст. откл: {{aggregated.StdDevAvgSystem.ToString("F2")}}</div></div>
                             <div class="stat-item"><h4>Среднее время ожидания</h4><div class="stat-value">{{aggregated.MeanAvgWait.ToString("F2")}} мин</div><div class="stat-deviation">Ст. откл: {{aggregated.StdDevAvgWait.ToString("F2")}}</div></div>
                             <div class="stat-item"><h4>Средняя загрузка касс</h4><div class="stat-value">{{(aggregated.MeanAvgUtil * 100).ToString("F1")}}%</div><div class="stat-deviation">Ст. откл: {{(aggregated.StdDevAvgUtil * 100).ToString("F1")}}%</div></div>
                         </div>

                         <h2>Сравнение показателей по репликациям</h2>
                         <div class="grid-container">
                             <div class="chart-container"><h3>Обслужено покупателей</h3><canvas id="servedChart"></canvas></div>
                             <div class="chart-container"><h3>Очередь в отделах</h3><canvas id="deptQueueRepChart"></canvas></div>
                             <div class="chart-container"><h3>Очередь в кассах</h3><canvas id="checkoutQueueRepChart"></canvas></div>
                             <div class="chart-container"><h3>Время в магазине</h3><canvas id="systemTimeChart"></canvas></div>
                             <div class="chart-container"><h3>Время ожидания</h3><canvas id="waitChart"></canvas></div>
                             <div class="chart-container"><h3>Загрузка касс</h3><canvas id="utilizationChart"></canvas></div>
                         </div>
                     </div>

                     <script>
                         const commonInteraction = {
                            interaction: { mode: 'nearest', intersect: false },
                            plugins: {
                                tooltip: { enabled: true, mode: 'nearest', intersect: false },
                                zoom: {
                                    pan: { enabled: true, mode: 'x' },
                                    zoom: { wheel: { enabled: true }, pinch: { enabled: true }, mode: 'x' }
                                }
                            }
                         };

                         // Синяя палитра
                         const bluePalette = {
                            light: '#63b3ed',
                            medium: '#4299e1', 
                            dark: '#3182ce',
                            navy: '#2c5282',
                            sky: '#90cdf4',
                            slate: '#4a5568'
                         };

                         const replicationData = [{{replicationData}}];
                         const labels = replicationData.map(d => `Р${d.rep}`);
                         const createChart = (id, config) => new Chart(document.getElementById(id), config);
                         
                         const createBarChart = (canvasId, data, label, color) => {
                             createChart(canvasId, { 
                                 type: 'bar', 
                                 data: { labels: labels, datasets: [{ label: label, data: data, backgroundColor: color + 'CC', borderColor: color, borderWidth: 1 }] },
                                 options: Object.assign({
                                     responsive: true,
                                     plugins: { legend: { display: false } },
                                     scales: { y: { beginAtZero: true } }
                                 }, commonInteraction)
                             });
                         };
                         
                         const createScatterChart = (canvasId, scatterData, maData, scatterLabel, color, title) => {
                            const datasets = [{
                                type: 'scatter',
                                label: scatterLabel,
                                data: scatterData,
                                backgroundColor: color + '99',
                                pointRadius: 3,
                                pointHoverRadius: 6
                            }];

                            if (maData && maData.length > 0) {
                                datasets.push({
                                    type: 'line',
                                    label: 'Среднее скользящее',
                                    data: maData,
                                    borderColor: bluePalette.navy,
                                    fill: false,
                                    pointRadius: 0,
                                    borderWidth: 2,
                                    tension: 0.3
                                });
                            }

                            createChart(canvasId, {
                                type: 'scatter',
                                data: { datasets: datasets },
                                options: Object.assign({
                                    responsive: true,
                                    plugins: { legend: { position: 'top' }, title: { display: !!title, text: title } },
                                    scales: { 
                                        x: { type: 'linear', position: 'bottom', title: { display: true, text: 'Время симуляции (мин)' } },
                                        y: { beginAtZero: true }
                                    }
                                }, commonInteraction)
                            });
                        };

                         // Графики по репликациям в синих тонах
                         createBarChart('servedChart', replicationData.map(d => d.served), 'Обслужено покупателей', bluePalette.light);
                         createBarChart('deptQueueRepChart', replicationData.map(d => d.deptQueue), 'Очередь в отделах', bluePalette.medium);
                         createBarChart('checkoutQueueRepChart', replicationData.map(d => d.checkoutQueue), 'Очередь в кассах', bluePalette.dark);
                         createBarChart('systemTimeChart', replicationData.map(d => d.system), 'Время в магазине (мин)', bluePalette.navy);
                         createBarChart('waitChart', replicationData.map(d => d.wait), 'Время ожидания (мин)', bluePalette.sky);
                         createBarChart('utilizationChart', replicationData.map(d => d.util), 'Загрузка касс (%)', bluePalette.slate);

                         // Графики для одного прогона в синих тонах
                         createChart('deptQueueChart', {
                            type: 'line',
                            data: { 
                                datasets: [
                                {
                                    label: 'Очередь в отделах',
                                    data: [{{deptQueueData}}],
                                    borderColor: bluePalette.medium,
                                    backgroundColor: bluePalette.medium + '33',
                                    fill: true,
                                    stepped: true,
                                    pointRadius: 0
                                },
                                {
                                    label: 'Среднее скользящее',
                                    data: [{{deptQueueMaJson}}],
                                    borderColor: bluePalette.navy,
                                    fill: false,
                                    pointRadius: 0,
                                    borderWidth: 2
                                }] 
                            },
                            options: Object.assign({
                                responsive: true,
                                plugins: { legend: { position: 'top' } },
                                scales: {
                                    x: { type: 'linear', position: 'bottom', title: { display: true, text: 'Время симуляции (мин)' } },
                                    y: { beginAtZero: true, title: { display: true, text: 'Кол-во клиентов' }, ticks: { stepSize: 1 } }
                                }
                            }, commonInteraction)
                         });

                         createChart('checkoutQueueChart', {
                            type: 'line',
                            data: { 
                                datasets: [
                                {
                                    label: 'Очередь в кассах',
                                    data: [{{checkoutQueueData}}],
                                    borderColor: bluePalette.dark,
                                    backgroundColor: bluePalette.dark + '33',
                                    fill: true,
                                    stepped: true,
                                    pointRadius: 0
                                },
                                {
                                    label: 'Среднее скользящее',
                                    data: [{{checkoutQueueMaJson}}],
                                    borderColor: bluePalette.navy,
                                    fill: false,
                                    pointRadius: 0,
                                    borderWidth: 2
                                }] 
                            },
                            options: Object.assign({
                                responsive: true,
                                plugins: { legend: { position: 'top' } },
                                scales: {
                                    x: { type: 'linear', position: 'bottom', title: { display: true, text: 'Время симуляции (мин)' } },
                                    y: { beginAtZero: true, title: { display: true, text: 'Кол-во клиентов' }, ticks: { stepSize: 1 } }
                                }
                            }, commonInteraction)
                         });

                         createChart('servedHistoryChart', {
                            type: 'line',
                            data: {
                                datasets: [
                                {
                                    label: 'Обслужено (кумулятивно)',
                                    data: [{{servedHistoryData}}],
                                    borderColor: bluePalette.navy,
                                    backgroundColor: bluePalette.navy + '33',
                                    fill: false,
                                    stepped: true,
                                    pointRadius: 0
                                }]
                            },
                            options: Object.assign({
                                responsive: true,
                                plugins: { legend: { position: 'top' } },
                                scales: {
                                    x: { type: 'linear', position: 'bottom', title: { display: true, text: 'Время симуляции (мин)' } },
                                    y: { beginAtZero: true, title: { display: true, text: 'Кол-во обслуженных' } }
                                }
                            }, commonInteraction)
                         });

                         createChart('checkoutUtilChart', {
                            type: 'line',
                            data: {
                                datasets: [
                                {
                                    label: 'Загрузка касс',
                                    data: [{{checkoutUtilData}}],
                                    borderColor: bluePalette.sky,
                                    backgroundColor: bluePalette.sky + '33',
                                    fill: true,
                                    pointRadius: 0
                                },
                                {
                                    label: 'Среднее скользящее',
                                    data: [{{checkoutUtilMaJson}}],
                                    borderColor: bluePalette.navy,
                                    backgroundColor: bluePalette.navy + '33',
                                    fill: false,
                                    pointRadius: 0,
                                    borderWidth: 2,
                                    tension: 0.3
                                }]
                            },
                            options: Object.assign({
                                responsive: true,
                                plugins: { legend: { position: 'top' } },
                                scales: {
                                    x: { type: 'linear', position: 'bottom', title: { display: true, text: 'Время симуляции (мин)' } },
                                    y: { beginAtZero: true, max: 1, title: { display: true, text: 'Доля занятых (0..1)' } }
                                }
                            }, commonInteraction)
                         });

                         // Распределения в синих тонах
                         createScatterChart('deptServiceChart', [{{deptServiceData}}], [{{deptServiceMaJson}}], 'Время обслуживания', bluePalette.light, 'Время обслуживания в отделах');
                         createScatterChart('checkoutTimeChart', [{{checkoutTimeData}}], [{{checkoutTimeMaJson}}], 'Время расчета', bluePalette.medium, 'Время расчета в кассе');
                         createScatterChart('interArrivalChart', [{{interArrivalData}}], [], 'Интервал прибытия', bluePalette.sky, 'Интервал между прибытием');
                         createScatterChart('deptPerCustomerChart', [{{deptPerCustData}}], [], 'Отделы на клиента', bluePalette.dark, 'Кол-во отделов на покупателя');

                         // Метрики по клиентам в синих тонах
                         createScatterChart('perCustomerSystemChart', [{{perCustSystemData}}], [{{perCustSystemMaJson}}], 'Время в системе', bluePalette.navy, 'Время в системе (по клиентам)');
                         createScatterChart('perCustomerWaitChart', [{{perCustWaitData}}], [{{perCustWaitMaJson}}], 'Время ожидания', bluePalette.slate, 'Время ожидания (по клиентам)');

                     </script>
                 </body>
                 </html>
                 """;
    }
}
    public class Program
    {
        static void Main(string[] args)
        {
            var cfg = new SimulatorConfig();

            Console.WriteLine("--- Запуск симуляции продовольственного магазина ---");
            var sim = new FoodStoreSimulator(cfg, trace: true);
            sim.Run();
            var result = sim.GetResult();

            Console.WriteLine("\n--- Результаты одиночной симуляции ---");
            Console.WriteLine($"Прибыло клиентов: {result.CustomersArrived}");
            Console.WriteLine($"1. Обслужено клиентов: {result.CustomersServed}");
            Console.WriteLine($"2. Средняя очередь в отделах: {result.AverageDepartmentQueueLength:0.##} чел.");
            Console.WriteLine($"3. Средняя очередь в кассах: {result.AverageCheckoutQueueLength:0.##} чел.");
            Console.WriteLine($"4. Среднее время в системе: {result.AverageSystemTime:0.##} мин.");
            Console.WriteLine($"5. Среднее время ожидания: {result.AverageWaitingTime:0.##} мин.");
            Console.WriteLine($"6. Средняя загрузка касс: {result.CheckoutUtilizations.Average():P1}");
            
            Console.WriteLine("\n--- Верификация модели: 10 репликаций ---");
            var agg = FoodStoreSimulator.VerifyWithReplications(cfg, replications: 10, trace: false);
            
            Console.WriteLine("\n--- Агрегированные результаты по 10 репликациям ---");
            Console.WriteLine($"1. Среднее кол-во обслуженных: {agg.MeanCustomersServed:0.##} (Ст. откл: {agg.StdDevCustomersServed:0.##})");
            Console.WriteLine($"2. Средняя очередь в отделах: {agg.MeanAvgDepartmentQueue:0.##} (Ст. откл: {agg.StdDevAvgDepartmentQueue:0.##})");
            Console.WriteLine($"3. Средняя очередь в кассах: {agg.MeanAvgCheckoutQueue:0.##} (Ст. откл: {agg.StdDevAvgCheckoutQueue:0.##})");
            Console.WriteLine($"4. Среднее время в системе: {agg.MeanAvgSystem:0.##} (Ст. откл: {agg.StdDevAvgSystem:0.##})");
            Console.WriteLine($"5. Среднее время ожидания: {agg.MeanAvgWait:0.##} (Ст. откл: {agg.StdDevAvgWait:0.##})");
            Console.WriteLine($"6. Средняя загрузка касс: {agg.MeanAvgUtil:P1} (Ст. откл: {agg.StdDevAvgUtil:P1})");

            ChartGenerator.GenerateHtmlReport(result, agg);
            
            Console.WriteLine("\n\n" + new string('=', 70));
            Console.WriteLine("\n\n" + new string('=', 70));
            Console.WriteLine(new string('=', 70));
        
            //var cfg = new SimulatorConfig();
            var lab2 = new Lab2Analysis(cfg);
            var results = lab2.RunAllTasks();
        
            // Генерация полноценного отчета с графиками
            Lab2ReportGenerator.GenerateFullReport(results, "lab2_full_report.html");
            
            Console.WriteLine("\nГотово.");
        }
    }
}
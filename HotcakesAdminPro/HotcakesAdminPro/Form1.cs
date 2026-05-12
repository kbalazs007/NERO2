using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;
using System.Windows.Forms.DataVisualization.Charting;
using System.Text.RegularExpressions;

namespace HotcakesAdminPro
{
    public partial class Form1 : Form
    {
        // --- API ÉS FÁJL BEÁLLÍTÁSOK ---
        private const string BaseUrl = "http://nerokozmetika.hu/DesktopModules/Hotcakes/API/rest/v1/";
        private const string ApiKey = "1-3518c8a8-8059-47bf-9918-5dc030e1ad34";
        private static readonly HttpClient client = new HttpClient();

        // Ez a szótár tárolja a Python által kinyert SKU -> Szín párokat
        private Dictionary<string, string> SkuColorMap = new Dictionary<string, string>();
        private Chart chartColors;
        private Chart chartWeeklyColors;

        private Chart chartVip;

        private void SetupVipUI()
        {
            // 1. VEZÉRLŐPULT (Bal oldal)
            btnLoadVip.Location = new System.Drawing.Point(20, 20);
            btnLoadVip.Width = 200;
            btnLoadVip.Height = 35;

            cmbVipFilter.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbVipFilter.Items.Clear();
            cmbVipFilter.Items.AddRange(new string[] { "Összes vásárló", "Bajnokok", "Hűségesek", "Veszélyeztetettek", "Hibernáltak", "Rendszeresek", "Újak" });
            cmbVipFilter.Location = new System.Drawing.Point(20, 70);
            cmbVipFilter.Width = 200;

            btnExportVip.Location = new System.Drawing.Point(20, 110);
            btnExportVip.Width = 200;
            btnExportVip.Height = 35;

            // 2. DIAGRAM (Jobb oldal)
            chartVip = new Chart();
            chartVip.Location = new System.Drawing.Point(250, 20);
            chartVip.Width = 450;

            // --- MÓDOSÍTÁS: A diagram magassága megnövelve 300-ra ---
            chartVip.Height = 300;

            ChartArea ca = new ChartArea("VipArea");
            ca.Area3DStyle.Enable3D = false;
            chartVip.ChartAreas.Add(ca);

            Series s = new Series("VIP");
            s.ChartType = SeriesChartType.Pie;
            s.IsValueShownAsLabel = true;
            s["PieLabelStyle"] = "Outside";
            chartVip.Series.Add(s);
            chartVip.Titles.Add("Vásárlói szegmensek eloszlása");

            cmbVipFilter.Parent.Controls.Add(chartVip);

            // 3. TÁBLÁZAT (Alul)
            // --- MÓDOSÍTÁS: A táblázat lejjebb tolva, hogy adjon helyet a nagyobb diagramnak ---
            gridVip.Top = 340;
            gridVip.Left = 20;
            gridVip.Width = cmbVipFilter.Parent.Width - 40;
            gridVip.Height = cmbVipFilter.Parent.Height - 360;

            gridVip.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            // 4. Szűrő elindítása
            cmbVipFilter.SelectedIndex = 0;
        }

        // --- ADATSTRUKTÚRA A TÁBLÁZATHOZ ÉS ELEMZÉSHEZ ---
        public class ProductStat
        {
            public string ProductId { get; set; }
            public string Sku { get; set; }
            public string Name { get; set; }
            public string Color { get; set; }
            public int QuantitySold { get; set; }
            public decimal TotalRevenue { get; set; }
            public HashSet<string> OrderIdsContaining { get; set; } = new HashSet<string>();
        }

        // --- ÚJ: VÁSÁRLÓI ADATMODELL A VIP SZEGMENTÁCIÓHOZ ---
        public class CustomerStat
        {
            public string Email { get; set; }
            public string FirstName { get; set; }
            public string LastName { get; set; }
            public int OrderCount { get; set; }
            public decimal TotalSpent { get; set; }
            public DateTime LastOrderDate { get; set; }
            public string Segment { get; set; }

            public string FullName => $"{FirstName} {LastName}".Trim();

            // Kiszámolja, hány napja rendelt utoljára
            public int DaysSinceLastOrder => (int)(DateTime.UtcNow - LastOrderDate).TotalDays;
        }

        // --- BESZERZÉSI ADATMODELL ---
        public class BrandStat
        {
            public string BrandName { get; set; }
            public int SoldQty { get; set; }
            public decimal Revenue { get; set; }

            // Mennyit? (+50% puffer)
            public int RecommendedBuy => (int)Math.Ceiling(SoldQty * 1.5);

            // Mikor és Miért? (Forgási sebesség alapján)
            public string Urgency => SoldQty >= 10 ? "🔴 Sürgős (Azonnal)" : (SoldQty >= 4 ? "🟡 Normál (Eti)" : "🟢 Ráérős (Havi)");
        }

        // UI Elemek a kódhoz (A gombod már megvan a Designerből, azt nem írjuk ide!)
        private DataGridView gridProcurement;
        private Chart chartProcurement;
        private Button btnLoadProcurement;

        // Ebben a listában tároljuk az összes vásárlót, hogy tudjunk rajtuk szűrni
        private List<CustomerStat> allCustomers = new List<CustomerStat>();

        // --- A VALÓDI SZÍNEK (RGB) SZÓTÁRA ---
        private readonly Dictionary<string, System.Drawing.Color> RealColors = new Dictionary<string, System.Drawing.Color>
        {
            { "Piros", System.Drawing.Color.FromArgb(220, 20, 40) },
            { "Bordó", System.Drawing.Color.FromArgb(120, 10, 30) },
            { "Rózsaszín", System.Drawing.Color.FromArgb(255, 150, 180) },
            { "Pink", System.Drawing.Color.FromArgb(230, 50, 130) },
            { "Nude", System.Drawing.Color.FromArgb(235, 205, 180) },
            { "Fehér", System.Drawing.Color.FromArgb(240, 240, 240) }, // Kicsit szürkés, hogy látszódjon a fehér háttéren
            { "Fekete", System.Drawing.Color.FromArgb(30, 30, 30) },
            { "Kék", System.Drawing.Color.FromArgb(50, 100, 200) },
            { "Lila", System.Drawing.Color.FromArgb(150, 80, 180) },
            { "Zöld", System.Drawing.Color.FromArgb(80, 180, 100) },
            { "Menta", System.Drawing.Color.FromArgb(160, 230, 190) },
            { "Sárga", System.Drawing.Color.FromArgb(250, 230, 80) },
            { "Narancs", System.Drawing.Color.FromArgb(240, 130, 40) },
            { "Barack", System.Drawing.Color.FromArgb(255, 180, 140) },
            { "Barna", System.Drawing.Color.FromArgb(140, 90, 60) },
            { "Szürke", System.Drawing.Color.FromArgb(150, 150, 150) },
            { "Arany", System.Drawing.Color.FromArgb(210, 180, 80) },
            { "Ezüst", System.Drawing.Color.FromArgb(190, 190, 190) },
            { "Neon", System.Drawing.Color.FromArgb(200, 255, 50) },
            { "Átlátszó", System.Drawing.Color.FromArgb(200, 220, 255) } // Halvány jégkék, hogy érzékeltesse
        };



        public Form1()
        {
            InitializeComponent();
            LoadSkuColors(); // CSV betöltése induláskor
            SetupVipGrid();
            SetupChart();

            SetupVipUI();

            SetupProcurementUI();

            SetupOverviewChart();

            btnLoadColors.Click += btnLoadColors_Click;
        }



        // --- CSV BETÖLTÉSE ---
        private void LoadSkuColors()
        {
            try
            {
                // CSV-hez
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sku_colors.csv");

                if (!File.Exists(path))
                {
                    MessageBox.Show("A 'sku_colors.csv' nem található a megadott útvonalon! A statisztika nem fog működni.", "Hiányzó adatfájl");
                    return;
                }

                SkuColorMap.Clear();
                var lines = File.ReadAllLines(path);

                // Fejléc kihagyása (Skip 1), majd feldolgozás
                foreach (var line in lines.Skip(1))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    var parts = line.Split(',');
                    if (parts.Length >= 2)
                    {
                        string sku = parts[0].Trim();
                        string color = parts[1].Trim();
                        SkuColorMap[sku] = color;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Hiba a CSV betöltése közben: " + ex.Message);
            }
        }

        private void SetupChart()
        {
            chartColors = new Chart();

            // KIKAPCSOLJUK A DOCKOLÁST - Kézzel fogjuk elhelyezni!
            chartColors.Dock = DockStyle.None;

            // Beállítjuk a Horgonyokat, hogy kövesse az ablak méretezését
            chartColors.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            // PIXEL PONTOS POZÍCIONÁLÁS:
            chartColors.Top = 120; // Pontosan a felső panel alatt kezdődjön
            chartColors.Left = 0;
            chartColors.Width = tabPage1.Width;

            // A magassága = a fül teljes magassága MÍNUSZ a felső panel (120) MÍNUSZ az alsó panel (200)
            chartColors.Height = tabPage1.Height - 120 - 200;

            ChartArea chartArea = new ChartArea("MainArea");
            chartArea.Area3DStyle.Enable3D = false;
            chartColors.ChartAreas.Add(chartArea);

            tabPage1.Controls.Add(chartColors);

            chartColors.Series.Clear();
            Series series = new Series("Színek");
            series.ChartType = SeriesChartType.Pie;

            series["PieLabelStyle"] = "Outside";

            chartColors.Series.Add(series);
            chartColors.Titles.Clear();
            chartColors.Titles.Add("Legnépszerűbb Színek Megoszlása (TOP 8)");

            // Táblázat oszlopainak beállítása
            gridTopProducts.Columns.Clear();
            gridTopProducts.Columns.Add("Name", "Termék neve");
            gridTopProducts.Columns.Add("Sku", "SKU");
            gridTopProducts.Columns.Add("Color", "Szín");
            gridTopProducts.Columns.Add("Qty", "Eladott db");
            gridTopProducts.Columns.Add("Revenue", "Bevétel ebből");

            gridTopProducts.Columns["Revenue"].DefaultCellStyle.Format = "N0";
            gridTopProducts.Columns["Revenue"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            gridTopProducts.Columns["Qty"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        }

        private void SetupOverviewChart()
        {
            chartWeeklyColors = new Chart();

            // Kitölti az üres helyet
            chartWeeklyColors.Dock = DockStyle.Fill;

            ChartArea chartArea = new ChartArea("OverviewArea");
            chartArea.Area3DStyle.Enable3D = false;
            chartWeeklyColors.ChartAreas.Add(chartArea);

            // Hozzáadjuk a fülhöz (IDE ÍRD AZ ÚJ FÜLED NEVÉT!)
            tabPageOverview.Controls.Add(chartWeeklyColors);

            // Hátraküldjük, hogy ne takarja el a felső panelt a bevételekkel
            chartWeeklyColors.SendToBack();
        }

        // TabOverview

        private async Task LoadOverviewData()
        {
            try
            {
                DateTime sevenDaysAgo = DateTime.UtcNow.AddDays(-7);
                // Ezek kellenek a diagramhoz
                Dictionary<string, int> weeklyColorStats = new Dictionary<string, int>();
                Dictionary<string, string> skuCache = new Dictionary<string, string>();

                string ordersJson = await GetApiDataAsync("orders");
                JObject ordersData = JObject.Parse(ordersJson);
                JArray ordersArray = ordersData["Content"] as JArray;

                // 1. KPI-ok (Bevétel, Vásárlók) - Ezt a részt teszteljük a StatService-szel!
                var statService = new StatService();
                var summary = statService.CalculateWeeklySummary(ordersArray, sevenDaysAgo);

                lblWeeklyRevenue.Text = $"Heti forgalom: {summary.Revenue:N0} Ft";
                lblWeeklyCustomers.Text = $"Heti vásárlók száma: {summary.CustomerCount} fő";

                // 2. SZÍNSTATISZTIKA ÚJRAÉPÍTÉSE (A diagramhoz)
                if (ordersArray != null)
                {
                    foreach (JObject order in ordersArray.OfType<JObject>())
                    {
                        DateTime orderDate = order["TimeOfOrderUtc"] != null ? (DateTime)order["TimeOfOrderUtc"] : DateTime.MinValue;

                        if (orderDate >= sevenDaysAgo)
                        {
                            string orderBvin = order["bvin"]?.ToString() ?? order["Bvin"]?.ToString();
                            // Részletes rendelés lekérése a színek miatt
                            string detailJson = await GetApiDataAsync($"orders/{orderBvin}");
                            JObject fullOrder = (JObject)JObject.Parse(detailJson)["Content"];
                            JArray items = (fullOrder["Items"] as JArray) ?? (fullOrder["LineItems"] as JArray);

                            if (items != null)
                            {
                                foreach (JObject item in items.OfType<JObject>())
                                {
                                    string pid = item["ProductId"]?.ToString();
                                    int qty = 0;
                                    int.TryParse(item["Quantity"]?.ToString(), out qty);

                                    if (!string.IsNullOrEmpty(pid) && qty > 0)
                                    {
                                        string sku = skuCache.ContainsKey(pid) ? skuCache[pid] : "";
                                        if (string.IsNullOrEmpty(sku))
                                        {
                                            string pJson = await GetApiDataAsync($"products/{pid}");
                                            JObject productContent = JObject.Parse(pJson)["Content"] as JObject;
                                            sku = productContent?["Sku"]?.ToString() ?? "";
                                            skuCache[pid] = sku;
                                        }

                                        if (SkuColorMap.ContainsKey(sku))
                                        {
                                            string color = SkuColorMap[sku];
                                            if (!weeklyColorStats.ContainsKey(color)) weeklyColorStats[color] = 0;
                                            weeklyColorStats[color] += qty;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                // 3. DIAGRAM KIRAJZOLÁSA (Visszaépítve)
                chartWeeklyColors.Series.Clear();
                chartWeeklyColors.Titles.Clear();
                chartWeeklyColors.Titles.Add("Heti legnépszerűbb 5 árnyalat");

                Series s = new Series("HetiSzinek") { ChartType = SeriesChartType.Column, IsValueShownAsLabel = true };

                // Csak a top 5 színt rakjuk ki
                var top5 = weeklyColorStats.OrderByDescending(x => x.Value).Take(5);
                foreach (var stat in top5)
                {
                    int idx = s.Points.AddXY(stat.Key, stat.Value);
                    if (RealColors.ContainsKey(stat.Key))
                    {
                        s.Points[idx].Color = RealColors[stat.Key];
                    }
                }
                chartWeeklyColors.Series.Add(s);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Hiba az Áttekintés betöltésekor: " + ex.Message);
            }
        }

        // TavOverView vége

        // --- SZÍNSTATISZTIKA GENERÁLÁSA ---
        private async void btnLoadColors_Click(object sender, EventArgs e)
        {
            try
            {
                btnLoadColors.Enabled = false;
                btnLoadColors.Text = "BI Elemzés futtatása...";
                chartColors.Series["Színek"].Points.Clear();
                gridTopProducts.Rows.Clear();

                if (SkuColorMap.Count == 0)
                {
                    MessageBox.Show("Nincsenek betöltött SKU adatok a CSV-ből!");
                    return;
                }

                string ordersSummaryJson = await GetApiDataAsync("orders");
                JObject ordersSummaryData = JObject.Parse(ordersSummaryJson);

                Dictionary<string, string> skuCache = new Dictionary<string, string>();
                Dictionary<string, ProductStat> productStats = new Dictionary<string, ProductStat>();
                Dictionary<string, HashSet<string>> colorOrdersMap = new Dictionary<string, HashSet<string>>();
                //Dictionary<string, int> colorQuantityMap = new Dictionary<string, int>();
                var colorQuantityMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                // --- KPI Változók ---
                int totalValidOrders = 0;
                decimal totalRevenue = 0;
                int totalItemsSold = 0;

                // Trend változók (Elmúlt 30 nap vs Előző 30 nap)
                DateTime now = DateTime.UtcNow;
                int ordersLast30 = 0, ordersPrev30 = 0;

                if (ordersSummaryData["Content"] is JArray ordersArray)
                {
                    foreach (JObject orderSummary in ordersArray.OfType<JObject>())
                    {
                        decimal orderGrandTotal = 0;
                        if (orderSummary["TotalGrand"] != null) decimal.TryParse(orderSummary["TotalGrand"].ToString(), out orderGrandTotal);

                        if (orderGrandTotal > 0)
                        {
                            totalValidOrders++;
                            totalRevenue += orderGrandTotal;

                            string orderBvin = orderSummary["bvin"]?.ToString() ?? orderSummary["Bvin"]?.ToString();
                            DateTime orderDate = DateTime.MinValue;
                            if (orderSummary["TimeOfOrderUtc"] != null)
                            {
                                // Egyszerűen "kikényszerítjük" (castoljuk) a már konvertált dátumot!
                                orderDate = (DateTime)orderSummary["TimeOfOrderUtc"];
                            }

                            if (orderDate >= now.AddDays(-30)) ordersLast30++;
                            else if (orderDate >= now.AddDays(-60)) ordersPrev30++;

                            // Részletes kosár lekérése
                            string singleOrderJson = await GetApiDataAsync($"orders/{orderBvin}");
                            JObject fullOrder = (JObject)JObject.Parse(singleOrderJson)["Content"];

                            JArray items = (fullOrder["Items"] as JArray) ?? (fullOrder["LineItems"] as JArray);
                            if (items != null)
                            {
                                foreach (JObject item in items.OfType<JObject>())
                                {
                                    string productId = item["ProductId"]?.ToString();
                                    string productName = item["ProductName"]?.ToString();

                                    int qty = 0;
                                    if (item["Quantity"] != null) int.TryParse(item["Quantity"].ToString(), out qty);

                                    decimal lineTotal = 0;
                                    if (item["LineTotal"] != null) decimal.TryParse(item["LineTotal"].ToString(), out lineTotal);

                                    totalItemsSold += qty;

                                    if (!string.IsNullOrEmpty(productId) && qty > 0)
                                    {
                                        string valodiSku = "";
                                        if (skuCache.ContainsKey(productId))
                                        {
                                            valodiSku = skuCache[productId];
                                        }
                                        else
                                        {
                                            string singleProductJson = await GetApiDataAsync($"products/{productId}");
                                            JObject fullProduct = JObject.Parse(singleProductJson)["Content"] as JObject;
                                            valodiSku = fullProduct?["Sku"]?.ToString() ?? "";
                                            skuCache[productId] = valodiSku;
                                        }

                                        if (!string.IsNullOrEmpty(valodiSku) && SkuColorMap.ContainsKey(valodiSku))
                                        {
                                            string color = SkuColorMap[valodiSku];

                                            // Szín statisztika frissítése
                                            if (!colorQuantityMap.ContainsKey(color)) colorQuantityMap[color] = 0;
                                            colorQuantityMap[color] += qty;

                                            if (!colorOrdersMap.ContainsKey(color)) colorOrdersMap[color] = new HashSet<string>();
                                            colorOrdersMap[color].Add(orderBvin);

                                            // Termék statisztika frissítése a Táblázathoz
                                            if (!productStats.ContainsKey(productId))
                                            {
                                                productStats[productId] = new ProductStat { ProductId = productId, Name = productName, Sku = valodiSku, Color = color };
                                            }
                                            productStats[productId].QuantitySold += qty;
                                            productStats[productId].TotalRevenue += lineTotal;
                                            productStats[productId].OrderIdsContaining.Add(orderBvin);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                // --- 1. KPI-ok KIÍRÁSA A CÍMKÉKRE ---
                decimal avgOrderValue = totalValidOrders > 0 ? (totalRevenue / totalValidOrders) : 0;

                // ÚJ RÉSZ: A logikát a StatService végzi
                var statService = new StatService();
                double diff = statService.CalculateTrend(ordersLast30, ordersPrev30);
                string trendText = statService.FormatTrendText(diff);

                lblTotalSold.Text = $"Eladott darab (összes): {totalItemsSold} db";
                lblTotalRevenue.Text = $"Bevétel: {totalRevenue:N0} Ft";
                lblAvgOrder.Text = $"Átlagos kosárérték: {avgOrderValue:N0} Ft\nRendelések: {ordersLast30} db elmúlt 30 napban{trendText}";

                // --- 2. KÖRDIAGRAM FRISSÍTÉSE ÉS SZÍNEZÉSE (TOP 8 Szín) ---
                var topColors = colorQuantityMap.OrderByDescending(x => x.Value).Take(8).ToList();

                // !!! JAVÍTÁS INDUL !!!
                // 1. Kiszámoljuk a CSAK a TOP 8 elemhez tartozó darabszámok összegét.
                // Ezzel fogunk osztani, hogy a torta 100%-ot adjon ki.
                int top8OsszesDarab = topColors.Sum(x => x.Value);

                // Biztonsági ellenőrzés (bár elvileg nem lehet 0, de jobb félni)
                if (top8OsszesDarab > 0)
                {
                    for (int i = 0; i < topColors.Count; i++)
                    {
                        string szinNeve = topColors[i].Key;
                        int darabszam = topColors[i].Value;

                        // Hozzáadjuk a pontot. Az X-et 0-nak hagyjuk, mert manuálisan feliratozzuk!
                        int ptIndex = chartColors.Series["Színek"].Points.AddXY(0, darabszam);
                        DataPoint pt = chartColors.Series["Színek"].Points[ptIndex];

                        // SZÍNEZÉS: Rárakjuk a tortaszeletre a valódi RGB színt!
                        if (RealColors.ContainsKey(szinNeve))
                        {
                            pt.Color = RealColors[szinNeve];
                        }

                        // JAVÍTOTT FELIRATOZÁS
                        // A 'totalItemsSold' helyett a 'top8OsszesDarab' -al osztunk!
                        double szazalekA_Tortaban = ((double)darabszam / top8OsszesDarab) * 100;
                        pt.Label = $"{szinNeve}\n{szazalekA_Tortaban:0.0}% ({darabszam} db)";

                        // Jelmagyarázat (Legend) - Ezt változatlanul hagyjuk, mert hasznos adat
                        int rendelesekAmibenBenneVolt = colorOrdersMap[szinNeve].Count;
                        double reszesedesARendelesekbol = ((double)rendelesekAmibenBenneVolt / totalValidOrders) * 100;
                        pt.LegendText = $"{szinNeve} - Kosarak {reszesedesARendelesekbol:0.0}%-ában";
                    }
                }
                else
                {
                    MessageBox.Show("Nincs megjeleníthető adat a diagramhoz.", "Nincs adat");
                }
                // !!! JAVÍTÁS VÉGE !!!

                // Csel: A Legend-be (jelmagyarázatba) beleírjuk, hogy a rendelések hány %-ában volt benne!
                for (int i = 0; i < topColors.Count; i++)
                {
                    string szinNeve = topColors[i].Key;
                    int darabszam = topColors[i].Value;
                    int rendelesekAmibenBenneVolt = colorOrdersMap[szinNeve].Count;
                    double reszesedesARendelesekbol = ((double)rendelesekAmibenBenneVolt / totalValidOrders) * 100;

                    chartColors.Series["Színek"].Points[i].LegendText = $"{szinNeve} ({darabszam} db) - Kosarak {reszesedesARendelesekbol:0.0}%-ában";
                }

                // --- 3. TÁBLÁZAT FELTÖLTÉSE (TOP Termékek) ---
                var topProducts = productStats.Values.OrderByDescending(x => x.TotalRevenue).Take(15);
                foreach (var prod in topProducts)
                {
                    gridTopProducts.Rows.Add(prod.Name, prod.Sku, prod.Color, prod.QuantitySold, prod.TotalRevenue);
                }

                btnLoadColors.Text = "Sikeres Elemzés!";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Hiba a BI elemzés közben:\n{ex.Message}", "Hiba", MessageBoxButtons.OK, MessageBoxIcon.Error);
                btnLoadColors.Text = "Hiba történt";
            }
            finally
            {
                btnLoadColors.Enabled = true;
            }
        }

        // --- KÖZÖS API HÍVÓ FÜGGVÉNY ---
        private async Task<string> GetApiDataAsync(string endpoint)
        {
            string url = $"{BaseUrl}{endpoint}?key={ApiKey}";
            HttpResponseMessage response = await client.GetAsync(url);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        // VIP táblázat inicializálása (Tab 2)
        private void SetupVipGrid()
        {
            gridVip.Columns.Clear();

            // Az új, 6 oszlopos elrendezés a VIP szegmentációhoz
            gridVip.Columns.Add("Segment", "Kategória");
            gridVip.Columns.Add("Name", "Név");
            gridVip.Columns.Add("Email", "Vásárló E-mail címe");
            gridVip.Columns.Add("OrderCount", "Rendelések száma");
            gridVip.Columns.Add("TotalSpent", "Összesen elköltve (Ft)");
            gridVip.Columns.Add("LastOrder", "Utolsó rendelés (napja)");

            // Pénzügyi formázás a költés oszlopra (ezres tagolás)
            gridVip.Columns["TotalSpent"].DefaultCellStyle.Format = "N0";
            gridVip.Columns["TotalSpent"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;

            // Az oszlopok automatikusan kitöltik a rendelkezésre álló helyet
            gridVip.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        }

        // ==========================================
        // 💎 HIÁNYZÓ ESEMÉNYKEZELŐK ÉS VIP LOGIKA
        // ==========================================

        // Üres Form Load (a Designer keresi)
        private async void Form1_Load(object sender, EventArgs e)
        {
            // Opcionális: Ha van más betöltendő dolog, az is jöhet ide
            await LoadOverviewData();
        }

        // Üres gomb kattintás (valószínűleg dupla kattintással jött létre véletlenül)
        private void btnLoadColors_Click_1(object sender, EventArgs e) { }

        // A VIP Vásárlók betöltő gombja
        private async void btnLoadVip_Click_1(object sender, EventArgs e)
        {
            try
            {
                btnLoadVip.Enabled = false;
                btnLoadVip.Text = "Kalkuláció folyamatban...";
                gridVip.Rows.Clear();
                allCustomers.Clear();

                string ordersJson = await GetApiDataAsync("orders");
                JObject ordersData = JObject.Parse(ordersJson);

                Dictionary<string, CustomerStat> customerDict = new Dictionary<string, CustomerStat>();

                foreach (var order in ordersData["Content"].OfType<JObject>())
                {
                    string email = order["UserEmail"]?.ToString();
                    if (string.IsNullOrEmpty(email)) continue;

                    decimal orderTotal = 0;
                    if (order["TotalGrand"] != null) decimal.TryParse(order["TotalGrand"].ToString(), out orderTotal);

                    DateTime orderDate = order["TimeOfOrderUtc"] != null ? (DateTime)order["TimeOfOrderUtc"] : DateTime.MinValue;

                    // Név kinyerése
                    string fName = order["BillingAddress"]?["FirstName"]?.ToString() ?? "";
                    string lName = order["BillingAddress"]?["LastName"]?.ToString() ?? "";

                    if (!customerDict.ContainsKey(email))
                    {
                        customerDict[email] = new CustomerStat
                        {
                            Email = email,
                            FirstName = fName,
                            LastName = lName,
                            OrderCount = 0,
                            TotalSpent = 0,
                            LastOrderDate = DateTime.MinValue
                        };
                    }

                    customerDict[email].OrderCount++;
                    customerDict[email].TotalSpent += orderTotal;

                    if (orderDate > customerDict[email].LastOrderDate)
                    {
                        customerDict[email].LastOrderDate = orderDate;
                        if (!string.IsNullOrEmpty(fName)) customerDict[email].FirstName = fName;
                        if (!string.IsNullOrEmpty(lName)) customerDict[email].LastName = lName;
                    }
                }

                // --- SZEGMENTÁCIÓS LOGIKA ---
                foreach (var cust in customerDict.Values)
                {
                    int days = cust.DaysSinceLastOrder;
                    int count = cust.OrderCount;

                    // Pontos prioritási sorrend fentről lefelé
                    if (days > 150) cust.Segment = "Hibernáltak";
                    else if (count >= 8 && days > 60) cust.Segment = "Veszélyeztetettek";
                    else if (count >= 15 && cust.TotalSpent >= 200000) cust.Segment = "Bajnokok";
                    else if (count >= 8) cust.Segment = "Hűségesek";
                    else if (count >= 3) cust.Segment = "Rendszeresek";
                    else cust.Segment = "Újak";

                    allCustomers.Add(cust);
                }

                UpdateVipUI();

                btnLoadVip.Text = "Sikeres frissítés!";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Hiba a VIP elemzés közben:\n{ex.Message}", "Hiba", MessageBoxButtons.OK, MessageBoxIcon.Error);
                btnLoadVip.Text = "VIP Vásárlók Keresése";
            }
            finally
            {
                btnLoadVip.Enabled = true;
            }
        }


        // Ezt hívjuk meg szűréskor és betöltéskor is
        private void UpdateVipUI()
        {
            gridVip.Rows.Clear();

            // Szűrő lekérése a ComboBox-ból
            string selectedFilter = cmbVipFilter.SelectedItem?.ToString() ?? "Összes vásárló";

            var filteredList = allCustomers.AsEnumerable();
            if (selectedFilter != "Összes vásárló")
            {
                filteredList = filteredList.Where(c => c.Segment == selectedFilter);
            }

            // Táblázat feltöltése (Költés alapján csökkenő sorrendben)
            foreach (var cust in filteredList.OrderByDescending(c => c.TotalSpent))
            {
                // 6 oszlopnak kell lennie a gridVip-ben! (Kategória, Név, Email, Rendelések, Összköltés, Utolsó rendelés)
                // Ha kevesebb van, cseréld le a SetupVipGrid() metódusod tartalmát arra, amit előzőleg küldtem.
                gridVip.Rows.Add(cust.Segment, cust.FullName, cust.Email, cust.OrderCount, cust.TotalSpent, cust.DaysSinceLastOrder);
            }

            // Kördiagram frissítése
            chartVip.Series["VIP"].Points.Clear();
            var segmentCounts = allCustomers.GroupBy(c => c.Segment).Select(g => new { Segment = g.Key, Count = g.Count() });

            foreach (var sc in segmentCounts)
            {
                int ptIdx = chartVip.Series["VIP"].Points.AddXY(sc.Segment, sc.Count);
                chartVip.Series["VIP"].Points[ptIdx].Label = $"{sc.Segment}\n{sc.Count} fő";
            }
        }


        private void gridVip_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {

        }


        private void cmbVipFilter_SelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateVipUI();
        }

        private void btnExportVip_Click(object sender, EventArgs e)
        {
            if (gridVip.Rows.Count == 0)
            {
                MessageBox.Show("Nincs mit exportálni. Kérlek töltsd be az adatokat először!");
                return;
            }

            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Filter = "CSV fájl (*.csv)|*.csv";
            sfd.FileName = $"VIP_Vasarlok_{DateTime.Now:yyyyMMdd}.csv";

            if (sfd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    var lines = new List<string>();

                    // Fejléc (Pontosvessző kell az Excel magyar lokalizációja miatt)
                    lines.Add("Kategória;Név;E-mail;Rendelések száma;Összköltés (Ft);Utolsó rendelés napja");

                    foreach (DataGridViewRow row in gridVip.Rows)
                    {
                        if (row.IsNewRow) continue;

                        string kat = row.Cells[0].Value?.ToString();
                        string nev = row.Cells[1].Value?.ToString();
                        string email = row.Cells[2].Value?.ToString();
                        string rendelesek = row.Cells[3].Value?.ToString();
                        string koltes = row.Cells[4].Value?.ToString();
                        string utolso = row.Cells[5].Value?.ToString();

                        lines.Add($"{kat};{nev};{email};{rendelesek};{koltes};{utolso}");
                    }

                    // Mentés UTF8 kódolással BOM-mal az ékezetek miatt
                    File.WriteAllLines(sfd.FileName, lines, new System.Text.UTF8Encoding(true));
                    MessageBox.Show("Sikeres exportálás!\nA fájl megnyitható Excellel.", "Export Kész", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Hiba a fájl mentésekor: " + ex.Message);
                }
            }
        }

        // EZ FUT LE, AMIKOR RÁKATTINTASZ AZ "Analizálás" GOMBRA
        private async void btnLoadProcurement_Click(object sender, EventArgs e)
        {
            try
            {
                btnLoadProcurement.Enabled = false;
                btnLoadProcurement.Text = "Adatok kinyerése...";
                gridProcurement.Rows.Clear();
                chartProcurement.Series["Beszerzés"].Points.Clear();

                string ordersJson = await GetApiDataAsync("orders");
                JObject ordersData = JObject.Parse(ordersJson);

                var brandStats = new Dictionary<string, BrandStat>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> skuCache = new Dictionary<string, string>();
                Dictionary<string, string> nameCache = new Dictionary<string, string>();

                // Ugyanaz az adatkinyerő logika, amit eddig is használtunk
                foreach (var order in ordersData["Content"].OfType<JObject>())
                {
                    string orderBvin = order["bvin"]?.ToString() ?? order["Bvin"]?.ToString();
                    if (string.IsNullOrEmpty(orderBvin)) continue;

                    string detailJson = await GetApiDataAsync($"orders/{orderBvin}");
                    JObject fullOrder = (JObject)JObject.Parse(detailJson)["Content"];
                    JArray items = (fullOrder["Items"] as JArray) ?? (fullOrder["LineItems"] as JArray);

                    if (items != null)
                    {
                        foreach (JObject item in items.OfType<JObject>())
                        {
                            string pid = item["ProductId"]?.ToString();
                            int qty = 0;
                            if (item["Quantity"] != null) int.TryParse(item["Quantity"].ToString(), out qty);

                            decimal lineTotal = 0;
                            if (item["LineTotal"] != null) decimal.TryParse(item["LineTotal"].ToString(), out lineTotal);

                            if (!string.IsNullOrEmpty(pid) && qty > 0)
                            {
                                string sku = "", name = "";
                                if (skuCache.ContainsKey(pid))
                                {
                                    sku = skuCache[pid];
                                    name = nameCache[pid];
                                }
                                else
                                {
                                    string pJson = await GetApiDataAsync($"products/{pid}");
                                    JObject pContent = JObject.Parse(pJson)["Content"] as JObject;
                                    sku = pContent?["Sku"]?.ToString() ?? "";
                                    name = pContent?["ProductName"]?.ToString() ?? item["ProductName"]?.ToString() ?? "";
                                    skuCache[pid] = sku;
                                    nameCache[pid] = name;
                                }

                                string brand = ExtractBrand(sku, name);

                                if (!brandStats.ContainsKey(brand))
                                {
                                    brandStats[brand] = new BrandStat { BrandName = brand, SoldQty = 0, Revenue = 0 };
                                }

                                brandStats[brand].SoldQty += qty;
                                brandStats[brand].Revenue += lineTotal;
                            }
                        }
                    }
                }

                // --- UI FELTÖLTÉSE ---
                var sortedBrands = brandStats.Values.OrderByDescending(b => b.SoldQty).ToList();

                foreach (var b in sortedBrands)
                {
                    // Táblázat töltése
                    gridProcurement.Rows.Add(b.BrandName, b.SoldQty, b.Revenue, b.RecommendedBuy, b.Urgency);
                }

                // Diagram töltése (Csak a TOP 5 márka, megfordítva, hogy a legnagyobb legyen felül a Bar charton)
                var top5 = sortedBrands.Take(5).Reverse();
                foreach (var b in top5)
                {
                    chartProcurement.Series["Beszerzés"].Points.AddXY(b.BrandName, b.RecommendedBuy);
                }

                btnLoadProcurement.Text = "Analízis Kész!";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Hiba:\n{ex.Message}", "Hiba", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnLoadProcurement.Enabled = true;
            }
        }

        // AZ EXPORT GOMB MOST MÁR CSAK A TÁBLÁZATOT MENTI KI (Villámgyorsan!)
        private void btnExportProcurement_Click(object sender, EventArgs e)
        {
            if (gridProcurement.Rows.Count == 0)
            {
                MessageBox.Show("Nincs mit exportálni. Kérlek futtasd le az analízist először!");
                return;
            }

            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Filter = "CSV fájl (*.csv)|*.csv";
            sfd.FileName = $"Beszerzesi_Ajanlas_{DateTime.Now:yyyyMMdd}.csv";

            if (sfd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    var lines = new List<string>();
                    lines.Add("Márka;Eladott (db);Forgalom (Ft);Javasolt Beszerzés (db);Státusz");

                    foreach (DataGridViewRow row in gridProcurement.Rows)
                    {
                        string mark = row.Cells[0].Value?.ToString();
                        string elad = row.Cells[1].Value?.ToString();
                        string forg = row.Cells[2].Value?.ToString();
                        string besz = row.Cells[3].Value?.ToString();
                        string stat = row.Cells[4].Value?.ToString();

                        lines.Add($"{mark};{elad};{forg};{besz};{stat}");
                    }

                    File.WriteAllLines(sfd.FileName, lines, new System.Text.UTF8Encoding(true));
                    MessageBox.Show("Sikeres exportálás!", "Export Kész", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Hiba a mentésnél: " + ex.Message);
                }
            }
        }

        private void BtnInfoProcurement_Click(object sender, EventArgs e)
        {
            string infoText = "📊 BESZERZÉSI AJÁNLÁS METÓDUSA\n\n" +
                              "1. Eladott (db):\nAz eddigi összes sikeres rendelés alapján aggregált, ténylegesen eladott mennyiség.\n\n" +
                              "2. Javasolt Beszerzés (db):\nKéplet: [Eladott darab] × 1.5 (felfelé kerekítve).\n" +
                              "Magyarázat: A rendszer automatikusan számol egy +50%-os biztonsági puffert az eddigi fogyásra, hogy elkerüljük a készlethiányt (Out-of-Stock).\n\n" +
                              "3. Státusz / Határidő (Forgási sebesség):\n" +
                              "🔴 Sürgős (10+ eladás): Gyorsan forgó termék, azonnali utánrendelés javasolt.\n" +
                              "🟡 Normál (4-9 eladás): Stabilan fogyó termék, heti/kétheti beszerzési ciklus javasolt.\n" +
                              "🟢 Ráérős (1-3 eladás): Lassú forgású termék, elegendő havonta ellenőrizni a készletet.";

            MessageBox.Show(infoText, "Hogyan számol a rendszer?", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void SetupProcurementUI()
        {
            Control procTab = tabPageProcurement;

            // 1. FELSŐ SÁV: Gombok egy sorban
            btnLoadProcurement = new Button();
            btnLoadProcurement.Text = "Beszerzési Adatok Analizálása";
            btnLoadProcurement.Location = new System.Drawing.Point(20, 20);
            btnLoadProcurement.Width = 220;
            btnLoadProcurement.Height = 35;
            btnLoadProcurement.Click += btnLoadProcurement_Click;
            procTab.Controls.Add(btnLoadProcurement);

            btnExportProcurement.Location = new System.Drawing.Point(250, 20);
            btnExportProcurement.Width = 180;
            btnExportProcurement.Height = 35;
            btnExportProcurement.Text = "Exportálás (CSV)";

            Button btnInfoProcurement = new Button();
            btnInfoProcurement.Text = "❓ Számolási Infó";
            btnInfoProcurement.Location = new System.Drawing.Point(440, 20);
            btnInfoProcurement.Width = 150;
            btnInfoProcurement.Height = 35;
            btnInfoProcurement.Click += BtnInfoProcurement_Click;
            procTab.Controls.Add(btnInfoProcurement);

            // 2. KÖZÉPSŐ SÁV: Oszlopdiagram (Szélesre húzva a gombok alatt)
            chartProcurement = new Chart();
            chartProcurement.Location = new System.Drawing.Point(20, 75);
            chartProcurement.Width = procTab.Width - 40;
            chartProcurement.Height = 180;
            chartProcurement.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; // Nyúlik az ablakkal

            ChartArea ca = new ChartArea("ProcArea");
            ca.Area3DStyle.Enable3D = false;
            ca.AxisX.Interval = 1;
            chartProcurement.ChartAreas.Add(ca);

            Series s = new Series("Beszerzés");
            s.ChartType = SeriesChartType.Bar;
            s.IsValueShownAsLabel = true;
            s.Color = System.Drawing.Color.DodgerBlue;
            chartProcurement.Series.Add(s);
            chartProcurement.Titles.Add("TOP 5 Márka - Javasolt Beszerzési Mennyiség (db)");
            procTab.Controls.Add(chartProcurement);

            // 3. ALSÓ SÁV: Táblázat
            gridProcurement = new DataGridView();
            gridProcurement.Top = 270;
            gridProcurement.Left = 20;
            gridProcurement.Width = procTab.Width - 40;
            gridProcurement.Height = procTab.Height - 290;
            gridProcurement.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            gridProcurement.AllowUserToAddRows = false;
            gridProcurement.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

            gridProcurement.Columns.Add("Brand", "Márka / Gyártó");
            gridProcurement.Columns.Add("Sold", "Eladott (db)");
            gridProcurement.Columns.Add("Rev", "Forgalom (Ft)");
            gridProcurement.Columns.Add("Buy", "Javasolt Beszerzés (db)");
            gridProcurement.Columns.Add("Urgency", "Státusz / Határidő");

            gridProcurement.Columns["Rev"].DefaultCellStyle.Format = "N0";
            gridProcurement.Columns["Rev"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            gridProcurement.Columns["Buy"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            procTab.Controls.Add(gridProcurement);
        }

        // Segédfüggvény: Kibányássza a márkát az SKU-ból vagy a Névből (Adatbázisra optimalizálva!)
        private string ExtractBrand(string sku, string name)
        {
            string upperSku = sku.ToUpper();
            string upperName = name.ToUpper();

            // 1. A JSON FÁJL ALAPJÁN KIGYŰJTÖTT PONTOS MÁRKANEVEK
            string[] knownBrands = new string[]
            {
        "ADOPT NATURE", "ALOE VERA ORGANIC", "ALTERRA", "ALTRUIST", "AMBRE SOLAIRE",
        "APART", "APIVITA", "ATRIX", "B.TAN", "BABÉ", "BABA", "BAYLIS & HARDING",
        "BEAUTY OF JOSEON", "BILKA", "BIODERMA", "BONDI SANDS", "BRADOLIFE",
        "CAOLA", "CARROTEN", "CERAVE", "CLEANME LIFE", "CLEANME.LIFE", "COCOSOLIS",
        "DERMAFLORA", "DETTOL", "DOVE", "DR. KELEN", "DR.KELEN", "ESSIE"
            };

            foreach (var brand in knownBrands)
            {
                // Keresés a névben VAGY az SKU-ban (az SKU-ban kötőjellel is lehetnek, pl. DR-KELEN)
                if (upperName.Contains(brand) || upperSku.Contains(brand.Replace(" ", "-").Replace(".", "")))
                {
                    // Különleges írásmódú márkák formázása
                    if (brand == "B.TAN") return "B.Tan";
                    if (brand == "BABÉ") return "Babé";
                    if (brand == "DR.KELEN" || brand == "DR. KELEN") return "Dr. Kelen";
                    if (brand == "CLEANME LIFE" || brand == "CLEANME.LIFE") return "Cleanme.Life";
                    if (brand == "BAYLIS & HARDING") return "Baylis & Harding";
                    if (brand == "BEAUTY OF JOSEON") return "Beauty of Joseon";
                    if (brand == "ALOE VERA ORGANIC") return "Aloe Vera Organic";
                    if (brand == "ADOPT NATURE") return "Adopt Nature";
                    if (brand == "AMBRE SOLAIRE") return "Ambre Solaire";
                    if (brand == "BONDI SANDS") return "Bondi Sands";

                    // A többi márka egyszerű formázása (Első betű nagy, többi kicsi, pl: "Alterra")
                    return char.ToUpper(brand[0]) + brand.Substring(1).ToLower();
                }
            }

            // 2. SAJÁT MÁRKÁS TERMÉKEK (Amiknek nincs márkája a névben)
            // A JSON alapján ezeknek az SKU-ja LAKK, OIL, vagy a szokásos KRM, de nincs bennük nagy márkanév
            if (upperSku.StartsWith("LAKK") || upperSku.StartsWith("OIL") ||
                upperSku.StartsWith("KRM") || upperSku.StartsWith("NAP") || upperSku.StartsWith("SZP"))
            {
                return "Nero Kozmetikum (Saját márka)";
            }

            // 3. Biztonsági háló
            return "Egyéb Beszállító";
        }




    }
}
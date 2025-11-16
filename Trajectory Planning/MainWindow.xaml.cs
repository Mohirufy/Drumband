using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.Annotations;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Trajectory_Planning1
{
    public partial class MainWindow : Window
    {
        private SerialPort serialPort;
        private bool isConnected = false;
        private PlotModel model;
        private LineSeries armSeries;
        private LineSeries trailSeries;
        private List<LineSeries> ghostArms = new List<LineSeries>();
        private LineSeries segment1, segment2, segment3;

        // === DRUM SYSTEM ===
        private List<DrumPad> drumKit = new List<DrumPad>();
        private List<DrumBeat> drumSequence = new List<DrumBeat>();
        private List<(int s0, int s1, int s2, int s3, int delayMs, string action)> fullTrajectory
            = new List<(int, int, int, int, int, string)>();

        private List<(TextBox name, TextBox x, TextBox y, TextBox ori, Button delBtn)> drumRows
            = new List<(TextBox, TextBox, TextBox, TextBox, Button)>();

        private List<(ComboBox drum, TextBox delay, Button delBtn)> sequenceRows
            = new List<(ComboBox, TextBox, Button)>();

        public MainWindow()
        {
            InitializeComponent();
            InitializePlot();
            cmbPorts.ItemsSource = SerialPort.GetPortNames();
            if (cmbPorts.Items.Count > 0)
                cmbPorts.SelectedIndex = 0;

            // Add default drums
            AddDrumRow("Bass", "0", "20", "90");
            AddDrumRow("Snare", "10", "18", "45");
            AddDrumRow("HiHat", "-8", "22", "135");
            AddDrumRow("Crash", "-12", "24", "150");

            // Add default sequence
            AddBeatRow();
            AddBeatRow();
        }

        // === DRUM PAD DEFINITION ===
        public class DrumPad
        {
            public string Name { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public double Orientation { get; set; }

            public DrumPad(string name, double x, double y, double ori)
            {
                Name = name;
                X = x;
                Y = y;
                Orientation = ori;
            }
        }

        // === DRUM BEAT IN SEQUENCE ===
        public class DrumBeat
        {
            public string DrumName { get; set; }
            public int DelayAfter { get; set; } // milliseconds

            public DrumBeat(string name, int delay)
            {
                DrumName = name;
                DelayAfter = delay;
            }
        }

        private readonly Dictionary<int, (int min, int max)> servoRanges = new Dictionary<int, (int min, int max)>
        {
            { 0, (635, 2500) },   // Base rotation
            { 1, (500, 2500) },   // Z-axis vertical
            { 2, (500, 2430) },   // Joint 2
            { 3, (650, 2390) },   // Joint 3
        };

        private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbPorts.SelectedItem != null)
            {
                string selectedPort = cmbPorts.SelectedItem.ToString();
                Console.WriteLine("Selected port: " + selectedPort);
            }
        }

        private void btnConnect_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!isConnected)
                {
                    if (cmbPorts.SelectedItem == null)
                    {
                        MessageBox.Show("Please select a COM port first.");
                        return;
                    }

                    string portName = cmbPorts.SelectedItem.ToString();
                    serialPort = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One);
                    serialPort.Open();

                    isConnected = true;
                    btnConnect.Content = "Close Port";
                    MessageBox.Show($"Connected to {portName}", "Serial", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    if (serialPort != null && serialPort.IsOpen)
                        serialPort.Close();

                    isConnected = false;
                    btnConnect.Content = "Open Port";
                    MessageBox.Show("Port closed.", "Serial", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message, "Serial Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void btnConnectOrig_Click(object sender, RoutedEventArgs e)
        {
            if (serialPort == null || !serialPort.IsOpen)
            {
                MessageBox.Show("Serial port not open!");
                return;
            }

            string[] commands =
            {
                "#0 P1524 T2000",
                "#1 P765 T2000",
                "#2 P1528 T2000",
                "#3 P1446 T2000",
            };

            try
            {
                foreach (string cmd in commands)
                {
                    serialPort.WriteLine(cmd + "\r\n");
                    Console.WriteLine($"Sent: {cmd}");
                    await System.Threading.Tasks.Task.Delay(2000);
                }

                MessageBox.Show("Robot moved to origin.", "Origin", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        private void InitializePlot()
        {
            model = new PlotModel { Title = "Drum Kit Layout (Top View)" };

            model.Axes.Add(new LinearAxis
            {
                Position = AxisPosition.Bottom,
                Minimum = -30,
                Maximum = 30,
                MajorStep = 5,
                MinorStep = 1,
                AxislineStyle = LineStyle.Solid,
                AxislineColor = OxyColors.Black,
                Title = "X (cm)",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot,
                MajorGridlineColor = OxyColors.LightGray,
                MinorGridlineColor = OxyColors.LightGray
            });

            model.Axes.Add(new LinearAxis
            {
                Position = AxisPosition.Left,
                Minimum = 0,
                Maximum = 60,
                MajorStep = 10,
                MinorStep = 2,
                AxislineStyle = LineStyle.Solid,
                AxislineColor = OxyColors.Black,
                Title = "Y (cm)",
                MajorGridlineStyle = LineStyle.Solid,
                MinorGridlineStyle = LineStyle.Dot,
                MajorGridlineColor = OxyColors.LightGray,
                MinorGridlineColor = OxyColors.LightGray
            });

            armSeries = new LineSeries
            {
                Color = OxyColors.DarkGray,
                StrokeThickness = 3,
                Title = "Current Arm"
            };
            model.Series.Add(armSeries);

            trailSeries = new LineSeries
            {
                Color = OxyColors.Red,
                StrokeThickness = 2,
                Title = "Path",
                LineStyle = LineStyle.Solid,
                MarkerType = MarkerType.Circle,
                MarkerSize = 2,
                MarkerFill = OxyColors.Red
            };
            model.Series.Add(trailSeries);

            segment1 = new LineSeries { Color = OxyColors.Blue, StrokeThickness = 3 };
            segment2 = new LineSeries { Color = OxyColors.Green, StrokeThickness = 3 };
            segment3 = new LineSeries { Color = OxyColors.Orange, StrokeThickness = 3 };

            model.Series.Add(segment1);
            model.Series.Add(segment2);
            model.Series.Add(segment3);

            plotView.Model = model;
        }

        private void ArmDraw(double degT1, double degT2, double degT3)
        {
            if (!double.TryParse(txtA1.Text, out double a1)) a1 = 10;
            if (!double.TryParse(txtA2.Text, out double a2)) a2 = 8;
            if (!double.TryParse(txtA3.Text, out double a3)) a3 = 6;

            double t1 = degT1 * Math.PI / 180.0;
            double t2 = degT2 * Math.PI / 180.0;
            double t3 = degT3 * Math.PI / 180.0;

            double kx = a1 * Math.Cos(t1);
            double ky = a1 * Math.Sin(t1);

            double px = kx + a2 * Math.Cos(t1 + t2);
            double py = ky + a2 * Math.Sin(t1 + t2);

            double qx = px + a3 * Math.Cos(t1 + t2 + t3);
            double qy = py + a3 * Math.Sin(t1 + t2 + t3);

            var ghost = new LineSeries
            {
                Color = OxyColor.FromAColor(60, OxyColors.SkyBlue),
                StrokeThickness = 1.2,
                LineStyle = LineStyle.Solid
            };
            ghost.Points.Add(new DataPoint(0, 0));
            ghost.Points.Add(new DataPoint(kx, ky));
            ghost.Points.Add(new DataPoint(px, py));
            ghost.Points.Add(new DataPoint(qx, qy));

            model.Series.Add(ghost);
            ghostArms.Add(ghost);

            segment1.Points.Clear();
            segment1.Points.Add(new DataPoint(0, 0));
            segment1.Points.Add(new DataPoint(kx, ky));

            segment2.Points.Clear();
            segment2.Points.Add(new DataPoint(kx, ky));
            segment2.Points.Add(new DataPoint(px, py));

            segment3.Points.Clear();
            segment3.Points.Add(new DataPoint(px, py));
            segment3.Points.Add(new DataPoint(qx, qy));

            trailSeries.Points.Add(new DataPoint(qx, qy));

            const int maxGhost = 120;
            if (ghostArms.Count > maxGhost)
            {
                var oldest = ghostArms[0];
                model.Series.Remove(oldest);
                ghostArms.RemoveAt(0);
            }

            model.InvalidatePlot(true);
        }

        private void btnClearPath_Click(object sender, RoutedEventArgs e)
        {
            trailSeries.Points.Clear();
            foreach (var g in ghostArms)
                model.Series.Remove(g);
            ghostArms.Clear();
            segment1.Points.Clear();
            segment2.Points.Clear();
            segment3.Points.Clear();
            model.InvalidatePlot(true);
        }

        // === DRUM KIT UI METHODS ===

        private void AddDrumRow(string name = "", string x = "0", string y = "20", string ori = "90")
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 2, 0, 2)
            };

            var txtName = new TextBox { Width = 70, Margin = new Thickness(2), Text = name };
            var txtX = new TextBox { Width = 50, Margin = new Thickness(2), Text = x };
            var txtY = new TextBox { Width = 50, Margin = new Thickness(2), Text = y };
            var txtOri = new TextBox { Width = 50, Margin = new Thickness(2), Text = ori };

            var btnDel = new Button
            {
                Content = "X",
                Width = 25,
                Height = 22,
                Margin = new Thickness(4, 0, 0, 0),
                Tag = drumRows.Count
            };
            btnDel.Click += DeleteDrum_Click;

            panel.Children.Add(new Label { Content = "Name:", Width = 50, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            panel.Children.Add(txtName);
            panel.Children.Add(new Label { Content = "X:", Width = 25, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            panel.Children.Add(txtX);
            panel.Children.Add(new Label { Content = "Y:", Width = 25, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            panel.Children.Add(txtY);
            panel.Children.Add(new Label { Content = "Ori:", Width = 30, VerticalAlignment = System.Windows.VerticalAlignment.Center });
            panel.Children.Add(txtOri);
            panel.Children.Add(btnDel);

            drumKitPanel.Children.Add(panel);
            drumRows.Add((txtName, txtX, txtY, txtOri, btnDel));
        }

        private void btnAddDrum_Click(object sender, RoutedEventArgs e)
        {
            if (drumRows.Count >= 15)
            {
                MessageBox.Show("Maximum 15 drums!", "Limit", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AddDrumRow();
        }

        private void DeleteDrum_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int index)
            {
                if (drumRows.Count <= 1)
                {
                    MessageBox.Show("Minimum 1 drum required!", "Minimum", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                drumKitPanel.Children.RemoveAt(index);
                drumRows.RemoveAt(index);

                for (int i = 0; i < drumRows.Count; i++)
                    drumRows[i].delBtn.Tag = i;
            }
        }

        private void btnRemoveDrum_Click(object sender, RoutedEventArgs e)
        {
            if (drumRows.Count > 1)
            {
                int lastIndex = drumRows.Count - 1;
                drumKitPanel.Children.RemoveAt(lastIndex);
                drumRows.RemoveAt(lastIndex);
            }
            else
            {
                MessageBox.Show("Minimum 1 drum required!", "Minimum", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void btnSaveDrums_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ReadDrumKitFromUI();

                if (drumKit.Count < 1)
                {
                    MessageBox.Show("No drums to save!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                SaveFileDialog saveDialog = new SaveFileDialog
                {
                    Filter = "Drum Kit (*.drumkit)|*.drumkit",
                    DefaultExt = ".drumkit",
                    Title = "Save Drum Kit"
                };

                if (saveDialog.ShowDialog() == true)
                {
                    var culture = System.Globalization.CultureInfo.InvariantCulture;

                    using (StreamWriter writer = new StreamWriter(saveDialog.FileName))
                    {
                        writer.WriteLine("# Drum Kit Definition");
                        writer.WriteLine($"# Created: {DateTime.Now}");
                        writer.WriteLine("# Format: Name, X, Y, Orientation");
                        writer.WriteLine();

                        foreach (var drum in drumKit)
                        {
                            writer.WriteLine($"{drum.Name}, {drum.X.ToString("F2", culture)}, {drum.Y.ToString("F2", culture)}, {drum.Orientation.ToString("F2", culture)}");
                        }
                    }

                    MessageBox.Show($"Drum kit saved!\n{drumKit.Count} drums.", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnLoadDrums_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenFileDialog openDialog = new OpenFileDialog
                {
                    Filter = "Drum Kit (*.drumkit)|*.drumkit",
                    Title = "Load Drum Kit"
                };

                if (openDialog.ShowDialog() == true)
                {
                    drumKit.Clear();
                    var culture = System.Globalization.CultureInfo.InvariantCulture;

                    using (StreamReader reader = new StreamReader(openDialog.FileName))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.StartsWith("#") || string.IsNullOrWhiteSpace(line))
                                continue;

                            string[] parts = line.Split(',');
                            if (parts.Length >= 4)
                            {
                                string name = parts[0].Trim();
                                if (double.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, culture, out double x) &&
                                    double.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float, culture, out double y) &&
                                    double.TryParse(parts[3].Trim(), System.Globalization.NumberStyles.Float, culture, out double ori))
                                {
                                    drumKit.Add(new DrumPad(name, x, y, ori));
                                }
                            }
                        }
                    }

                    // Update UI
                    drumKitPanel.Children.Clear();
                    drumRows.Clear();

                    foreach (var drum in drumKit)
                    {
                        AddDrumRow(drum.Name, drum.X.ToString("F2"), drum.Y.ToString("F2"), drum.Orientation.ToString("F2"));
                    }

                    MessageBox.Show($"Loaded {drumKit.Count} drums!", "Loaded", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message, "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnVisualizeDrums_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ReadDrumKitFromUI();

                // Clear previous annotations
                model.Annotations.Clear();

                foreach (var drum in drumKit)
                {
                    // Draw circle for drum
                    var circle = new EllipseAnnotation
                    {
                        X = drum.X,
                        Y = drum.Y,
                        Width = 3,
                        Height = 3,
                        Fill = OxyColor.FromArgb(100, 255, 165, 0),
                        Stroke = OxyColors.Orange,
                        StrokeThickness = 2
                    };
                    model.Annotations.Add(circle);

                    // Add text label
                    var textAnnotation = new TextAnnotation
                    {
                        Text = drum.Name,
                        TextPosition = new DataPoint(drum.X, drum.Y + 2),
                        TextColor = OxyColors.DarkBlue,
                        FontSize = 10,
                        FontWeight = OxyPlot.FontWeights.Bold
                    };
                    model.Annotations.Add(textAnnotation);
                }

                model.InvalidatePlot(true);
                MessageBox.Show($"Visualized {drumKit.Count} drums on plot!", "Visualize", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message);
            }
        }

        // === DRUM SEQUENCE UI METHODS ===

        private void AddBeatRow()
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 2, 0, 2)
            };

            var lblNum = new Label
            {
                Content = $"{sequenceRows.Count + 1}.",
                Width = 25,
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            };

            var cmbDrum = new ComboBox
            {
                Width = 100,
                Margin = new Thickness(2)
            };
            UpdateDrumComboBox(cmbDrum);

            var txtDelay = new TextBox
            {
                Width = 60,
                Margin = new Thickness(2),
                Text = "300"
            };

            var btnDel = new Button
            {
                Content = "X",
                Width = 25,
                Height = 22,
                Margin = new Thickness(4, 0, 0, 0),
                Tag = sequenceRows.Count
            };
            btnDel.Click += DeleteBeat_Click;

            panel.Children.Add(lblNum);
            panel.Children.Add(new Label { Content = "Drum:", VerticalAlignment = System.Windows.VerticalAlignment.Center });
            panel.Children.Add(cmbDrum);
            panel.Children.Add(new Label { Content = "Delay(ms):", VerticalAlignment = System.Windows.VerticalAlignment.Center });
            panel.Children.Add(txtDelay);
            panel.Children.Add(btnDel);

            sequencePanel.Children.Add(panel);
            sequenceRows.Add((cmbDrum, txtDelay, btnDel));
        }

        private void UpdateDrumComboBox(ComboBox cmb)
        {
            ReadDrumKitFromUI();
            cmb.ItemsSource = drumKit.Select(d => d.Name).ToList();
            if (cmb.Items.Count > 0)
                cmb.SelectedIndex = 0;
        }

        private void btnAddBeat_Click(object sender, RoutedEventArgs e)
        {
            if (sequenceRows.Count >= 50)
            {
                MessageBox.Show("Maximum 50 beats!", "Limit", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AddBeatRow();
        }

        private void DeleteBeat_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int index)
            {
                sequencePanel.Children.RemoveAt(index);
                sequenceRows.RemoveAt(index);

                // Update numbering
                for (int i = 0; i < sequenceRows.Count; i++)
                {
                    var panel = sequencePanel.Children[i] as StackPanel;
                    if (panel != null && panel.Children[0] is Label lbl)
                    {
                        lbl.Content = $"{i + 1}.";
                    }
                    sequenceRows[i].delBtn.Tag = i;
                }
            }
        }

        private void btnRemoveBeat_Click(object sender, RoutedEventArgs e)
        {
            if (sequenceRows.Count > 0)
            {
                int lastIndex = sequenceRows.Count - 1;
                sequencePanel.Children.RemoveAt(lastIndex);
                sequenceRows.RemoveAt(lastIndex);
            }
        }

        private void btnClearSequence_Click(object sender, RoutedEventArgs e)
        {
            sequencePanel.Children.Clear();
            sequenceRows.Clear();
        }

        private void btnSaveSequence_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ReadSequenceFromUI();

                if (drumSequence.Count < 1)
                {
                    MessageBox.Show("No sequence to save!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                SaveFileDialog saveDialog = new SaveFileDialog
                {
                    Filter = "Drum Sequence (*.drumseq)|*.drumseq",
                    DefaultExt = ".drumseq",
                    Title = "Save Drum Sequence"
                };

                if (saveDialog.ShowDialog() == true)
                {
                    using (StreamWriter writer = new StreamWriter(saveDialog.FileName))
                    {
                        writer.WriteLine("# Drum Sequence");
                        writer.WriteLine($"# Created: {DateTime.Now}");
                        writer.WriteLine("# Format: DrumName, DelayAfter(ms)");
                        writer.WriteLine();

                        foreach (var beat in drumSequence)
                        {
                            writer.WriteLine($"{beat.DrumName}, {beat.DelayAfter}");
                        }
                    }

                    MessageBox.Show($"Sequence saved!\n{drumSequence.Count} beats.", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnLoadSequence_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenFileDialog openDialog = new OpenFileDialog
                {
                    Filter = "Drum Sequence (*.drumseq)|*.drumseq",
                    Title = "Load Drum Sequence"
                };

                if (openDialog.ShowDialog() == true)
                {
                    drumSequence.Clear();

                    using (StreamReader reader = new StreamReader(openDialog.FileName))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (line.StartsWith("#") || string.IsNullOrWhiteSpace(line))
                                continue;

                            string[] parts = line.Split(',');
                            if (parts.Length >= 2)
                            {
                                string name = parts[0].Trim();
                                if (int.TryParse(parts[1].Trim(), out int delay))
                                {
                                    drumSequence.Add(new DrumBeat(name, delay));
                                }
                            }
                        }
                    }

                    // Update UI
                    sequencePanel.Children.Clear();
                    sequenceRows.Clear();

                    foreach (var beat in drumSequence)
                    {
                        AddBeatRow();
                        int idx = sequenceRows.Count - 1;

                        var cmb = sequenceRows[idx].drum;
                        UpdateDrumComboBox(cmb);

                        // Select the drum
                        for (int i = 0; i < cmb.Items.Count; i++)
                        {
                            if (cmb.Items[i].ToString() == beat.DrumName)
                            {
                                cmb.SelectedIndex = i;
                                break;
                            }
                        }

                        sequenceRows[idx].delay.Text = beat.DelayAfter.ToString();
                    }

                    MessageBox.Show($"Loaded {drumSequence.Count} beats!", "Loaded", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error: " + ex.Message, "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // === TRAJECTORY GENERATION ===

        private void btnGenerateTrajectory_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ReadDrumKitFromUI();
                ReadSequenceFromUI();

                if (drumKit.Count == 0)
                {
                    MessageBox.Show("Please define drums first!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (drumSequence.Count == 0)
                {
                    MessageBox.Show("Please add beats to sequence!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                fullTrajectory.Clear();
                lbTrajectoryList.Items.Clear();

                double hoverZ = double.Parse(txtHoverZ.Text);
                double hitZ = double.Parse(txtHitZ.Text);
                int hitTime = int.Parse(txtHitTime.Text);

                foreach (var beat in drumSequence)
                {
                    var drum = drumKit.FirstOrDefault(d => d.Name == beat.DrumName);
                    if (drum == null)
                    {
                        MessageBox.Show($"Drum '{beat.DrumName}' not found in kit!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    // 1. Move to hover position
                    var hoverServos = XYZToServos(drum.X, drum.Y, hoverZ, drum.Orientation);
                    fullTrajectory.Add((hoverServos.s0, hoverServos.s1, hoverServos.s2, hoverServos.s3,
                                       300, $"Hover {drum.Name}"));
                    lbTrajectoryList.Items.Add($"[{hoverServos.s0,4}, {hoverServos.s1,4}, {hoverServos.s2,4}, {hoverServos.s3,4}] Hover {drum.Name}");

                    // 2. Hit drum
                    var hitServos = XYZToServos(drum.X, drum.Y, hitZ, drum.Orientation);
                    fullTrajectory.Add((hitServos.s0, hitServos.s1, hitServos.s2, hitServos.s3,
                                       hitTime, $"HIT {drum.Name}"));
                    lbTrajectoryList.Items.Add($"[{hitServos.s0,4}, {hitServos.s1,4}, {hitServos.s2,4}, {hitServos.s3,4}] HIT {drum.Name}");

                    // 3. Return to hover
                    fullTrajectory.Add((hoverServos.s0, hoverServos.s1, hoverServos.s2, hoverServos.s3,
                                       beat.DelayAfter, $"Return {drum.Name}"));
                    lbTrajectoryList.Items.Add($"[{hoverServos.s0,4}, {hoverServos.s1,4}, {hoverServos.s2,4}, {hoverServos.s3,4}] Return {drum.Name}");
                }

                MessageBox.Show($"Trajectory generated!\n{fullTrajectory.Count} movements for {drumSequence.Count} beats.",
                    "Success", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error generating trajectory: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void btnPlaySequence_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (fullTrajectory.Count == 0)
                {
                    MessageBox.Show("Please generate trajectory first!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (serialPort == null || !serialPort.IsOpen)
                {
                    MessageBox.Show("Serial port not connected!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                btnPlaySequence.IsEnabled = false;
                btnPlaySequence.Content = "⏸ PLAYING...";
                btnPlaySequence.Background = new SolidColorBrush(Colors.Yellow);

                int beatIndex = 0;
                foreach (var (s0, s1, s2, s3, delayMs, action) in fullTrajectory)
                {
                    // Send servo command
                    string cmd = $"#0 P{s0} T{delayMs} #1 P{s1} T{delayMs} #2 P{s2} T{delayMs} #3 P{s3} T{delayMs}";
                    serialPort.WriteLine(cmd + "\r\n");
                    Console.WriteLine($"Sent: {cmd} | {action}");

                    // === VISUALIZE ARM MOVEMENT ===
                    // Calculate actual position from servo values
                    double angle0 = ServoPWMToAngle(0, s0);
                    double angle2 = ServoPWMToAngle(2, s2);
                    double angle3 = ServoPWMToAngle(3, s3);

                    // Draw arm configuration
                    ArmDraw(angle0, angle2, angle3);

                    // Highlight current action in trajectory list
                    if (beatIndex < lbTrajectoryList.Items.Count)
                    {
                        lbTrajectoryList.SelectedIndex = beatIndex;
                        lbTrajectoryList.ScrollIntoView(lbTrajectoryList.SelectedItem);
                    }

                    await System.Threading.Tasks.Task.Delay(delayMs);
                    beatIndex++;
                }

                lbTrajectoryList.SelectedIndex = -1;
                btnPlaySequence.IsEnabled = true;
                btnPlaySequence.Content = "▶ PLAY DRUM SEQUENCE";
                btnPlaySequence.Background = new SolidColorBrush(Colors.LimeGreen);

                MessageBox.Show("Sequence complete!", "Done", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error playing sequence: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                btnPlaySequence.IsEnabled = true;
                btnPlaySequence.Content = "▶ PLAY DRUM SEQUENCE";
                btnPlaySequence.Background = new SolidColorBrush(Colors.LimeGreen);
            }
        }

        private async void btnTestHit_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ReadDrumKitFromUI();

                if (drumKit.Count == 0)
                {
                    MessageBox.Show("Please define at least one drum!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                if (serialPort == null || !serialPort.IsOpen)
                {
                    MessageBox.Show("Serial port not connected!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var firstDrum = drumKit[0];
                double hoverZ = double.Parse(txtHoverZ.Text);
                double hitZ = double.Parse(txtHitZ.Text);
                int hitTime = int.Parse(txtHitTime.Text);

                MessageBox.Show($"Testing hit on: {firstDrum.Name}\nWatch the visualization!", "Test", MessageBoxButton.OK, MessageBoxImage.Information);

                // Hover
                var hoverServos = XYZToServos(firstDrum.X, firstDrum.Y, hoverZ, firstDrum.Orientation);
                string cmd1 = $"#0 P{hoverServos.s0} T500 #1 P{hoverServos.s1} T500 #2 P{hoverServos.s2} T500 #3 P{hoverServos.s3} T500";
                serialPort.WriteLine(cmd1 + "\r\n");
                Console.WriteLine($"Hover: {cmd1}");

                // Visualize hover position
                double angle0 = ServoPWMToAngle(0, hoverServos.s0);
                double angle2 = ServoPWMToAngle(2, hoverServos.s2);
                double angle3 = ServoPWMToAngle(3, hoverServos.s3);
                ArmDraw(angle0, angle2, angle3);

                await System.Threading.Tasks.Task.Delay(500);

                // Hit
                var hitServos = XYZToServos(firstDrum.X, firstDrum.Y, hitZ, firstDrum.Orientation);
                string cmd2 = $"#0 P{hitServos.s0} T{hitTime} #1 P{hitServos.s1} T{hitTime} #2 P{hitServos.s2} T{hitTime} #3 P{hitServos.s3} T{hitTime}";
                serialPort.WriteLine(cmd2 + "\r\n");
                Console.WriteLine($"Hit: {cmd2}");

                // Visualize hit position
                angle0 = ServoPWMToAngle(0, hitServos.s0);
                angle2 = ServoPWMToAngle(2, hitServos.s2);
                angle3 = ServoPWMToAngle(3, hitServos.s3);
                ArmDraw(angle0, angle2, angle3);

                await System.Threading.Tasks.Task.Delay(hitTime);

                // Return
                string cmd3 = $"#0 P{hoverServos.s0} T300 #1 P{hoverServos.s1} T300 #2 P{hoverServos.s2} T300 #3 P{hoverServos.s3} T300";
                serialPort.WriteLine(cmd3 + "\r\n");
                Console.WriteLine($"Return: {cmd3}");

                // Visualize return to hover
                angle0 = ServoPWMToAngle(0, hoverServos.s0);
                angle2 = ServoPWMToAngle(2, hoverServos.s2);
                angle3 = ServoPWMToAngle(3, hoverServos.s3);
                ArmDraw(angle0, angle2, angle3);

                MessageBox.Show("Test complete!", "Test", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error testing hit: " + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // === HELPER METHODS ===

        private void ReadDrumKitFromUI()
        {
            drumKit.Clear();
            foreach (var row in drumRows)
            {
                string name = row.name.Text.Trim();
                if (string.IsNullOrEmpty(name)) continue;

                if (double.TryParse(row.x.Text, out double x) &&
                    double.TryParse(row.y.Text, out double y) &&
                    double.TryParse(row.ori.Text, out double ori))
                {
                    drumKit.Add(new DrumPad(name, x, y, ori));
                }
            }
        }

        private void ReadSequenceFromUI()
        {
            drumSequence.Clear();
            foreach (var row in sequenceRows)
            {
                if (row.drum.SelectedItem == null) continue;

                string drumName = row.drum.SelectedItem.ToString();
                if (int.TryParse(row.delay.Text, out int delay))
                {
                    drumSequence.Add(new DrumBeat(drumName, delay));
                }
            }
        }

        private (int s0, int s1, int s2, int s3) XYZToServos(double x, double y, double z, double orientation)
        {
            // Calculate joint angles for X, Y, Orientation (2D planar)
            var angles = WorkspaceToJointAngles(x, y, orientation);

            // Convert to servo PWM
            int pwm0 = AngleToServoPWM(0, angles.t1);
            int pwm1 = ZToServoPWM(z); // Z-axis
            int pwm2 = AngleToServoPWM(2, angles.t2);
            int pwm3 = AngleToServoPWM(3, angles.t3);

            return (pwm0, pwm1, pwm2, pwm3);
        }

        private (double t1, double t2, double t3) WorkspaceToJointAngles(double iqx, double iqy, double orientation)
        {
            double phi = orientation * Math.PI / 180.0;

            if (!double.TryParse(txtA1.Text, out double a1)) a1 = 10;
            if (!double.TryParse(txtA2.Text, out double a2)) a2 = 8;
            if (!double.TryParse(txtA3.Text, out double a3)) a3 = 6;

            double wx = iqx - a3 * Math.Cos(phi);
            double wy = iqy - a3 * Math.Sin(phi);

            double D = (wx * wx + wy * wy - a1 * a1 - a2 * a2) / (2 * a1 * a2);
            D = Math.Clamp(D, -1.0, 1.0);

            double t2 = -Math.Acos(D);
            double t1 = Math.Atan2(wy, wx) - Math.Atan2(a2 * Math.Sin(t2), a1 + a2 * Math.Cos(t2));
            double t3 = phi - t1 - t2;

            double degT1 = t1 * 180.0 / Math.PI;
            double degT2 = t2 * 180.0 / Math.PI;
            double degT3 = t3 * 180.0 / Math.PI;

            return (degT1, degT2, degT3);
        }

        private int ZToServoPWM(double z)
        {
            if (!servoRanges.TryGetValue(1, out var r))
                return 1500;

            // Map Z range (0-30 cm) to servo PWM range
            z = Math.Clamp(z, 0, 30);
            double pwm = r.min + (z / 30.0) * (r.max - r.min);
            return (int)Math.Round(pwm);
        }

        private int AngleToServoPWM(int servoIndex, double angle)
        {
            if (!servoRanges.TryGetValue(servoIndex, out var r))
                return 1500;

            int min = r.min;
            int max = r.max;
            double pwm = 0;

            if (servoIndex == 0)
            {
                // Base rotation: 0-180 degrees
                angle = Math.Clamp(angle, 0, 180);
                pwm = max - (angle / 180.0) * (max - min);
            }
            else if (servoIndex == 1)
            {
                // Z-axis (handled by ZToServoPWM)
                angle = Math.Clamp(angle, 0, 180);
                pwm = min + (angle / 180.0) * (max - min);
            }
            else
            {
                // Joints 2 and 3: -90 to +90 degrees
                angle = Math.Clamp(angle, -90, 90);
                double physicalAngle = angle + 90;
                pwm = max - (physicalAngle / 180.0) * (max - min);
            }

            return (int)Math.Round(pwm);
        }

        // === REVERSE CONVERSION: PWM to Angle for Visualization ===
        private double ServoPWMToAngle(int servoIndex, int pwm)
        {
            if (!servoRanges.TryGetValue(servoIndex, out var r))
                return 0;

            int min = r.min;
            int max = r.max;

            if (servoIndex == 0)
            {
                // Base rotation: reverse calculation
                double angle = 180.0 - ((pwm - min) * 180.0 / (max - min));
                return Math.Clamp(angle, 0, 180);
            }
            else if (servoIndex == 1)
            {
                // Z-axis
                double angle = ((pwm - min) * 180.0 / (max - min));
                return Math.Clamp(angle, 0, 180);
            }
            else
            {
                // Joints 2 and 3
                double physicalAngle = 180.0 - ((pwm - min) * 180.0 / (max - min));
                double angle = physicalAngle - 90;
                return Math.Clamp(angle, -90, 90);
            }
        }
    }
}
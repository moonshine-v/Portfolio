package application;

import javafx.geometry.Insets;
import javafx.geometry.Pos;
import javafx.scene.Node;
import javafx.scene.chart.*;
import javafx.scene.control.Label;
import javafx.scene.layout.*;
import javafx.scene.text.TextAlignment;

import java.util.Arrays;
import java.util.Map;

public class DashboardController {
    private final TaskManager taskManager;

    private GridPane view;
    private Label totalLabel;
    private Label activeLabel;
    private Label completedLabel;
    private Label criticalLabel;
    private Label budgetLabel;
    private Label avgAreaLabel;
    private Label avgProgressLabel;
    private Label topPriorityLabel;
    private Label missingBudgetLabel;

    private BarChart<String, Number> sectorChart;
    private PieChart defectChart;

    public DashboardController(TaskManager taskManager, LogController logController) {
        this.taskManager = taskManager;
        initializeUI();
    }

    private void initializeUI() {
        view = new GridPane();
        view.setPadding(new Insets(20));
        view.setHgap(20);
        view.setVgap(20);
        view.getStyleClass().add("content-pane");

        ColumnConstraints col1 = new ColumnConstraints();
        col1.setPercentWidth(50);
        ColumnConstraints col2 = new ColumnConstraints();
        col2.setPercentWidth(50);
        view.getColumnConstraints().addAll(col1, col2);

        FlowPane statsPane = new FlowPane();
        statsPane.setHgap(15);
        statsPane.setVgap(15);
        statsPane.setPrefWrapLength(1200);

        totalLabel = createStatCard("ЗАГАЛЬНО ЗАВДАНЬ", "0");
        activeLabel = createStatCard("АКТИВНІ", "0");
        completedLabel = createStatCard("ЗАВЕРШЕНІ", "0");
        criticalLabel = createStatCard("КРИТИЧНІ", "0");
        budgetLabel = createStatCard("ПОТРІБНИЙ БЮДЖЕТ", "$0");
        avgAreaLabel = createStatCard("СЕРЕДНЯ ПЛОЩА", "0 м²");
        avgProgressLabel = createStatCard("СЕРЕДНІЙ ПРОГРЕС", "0%");
        topPriorityLabel = createStatCard("ПРІОРИТЕТ №1", "—");
        missingBudgetLabel = createStatCard("ДЕФІЦИТ БЮДЖЕТУ", "$0");

        statsPane.getChildren().addAll(
                totalLabel,
                activeLabel,
                completedLabel,
                criticalLabel,
                budgetLabel,
                avgAreaLabel,
                avgProgressLabel,
                topPriorityLabel,
                missingBudgetLabel
        );

        VBox leftChartCard = new VBox(10);
        leftChartCard.getStyleClass().add("panel-card");
        leftChartCard.setPadding(new Insets(15));

        Label leftTitle = new Label("РОЗПОДІЛ ЗА СЕКТОРАМИ");
        leftTitle.getStyleClass().add("section-title");

        CategoryAxis xAxis = new CategoryAxis();
        xAxis.setLabel("Сектор");

        NumberAxis yAxis = new NumberAxis();
        yAxis.setLabel("Кількість задач");

        sectorChart = new BarChart<>(xAxis, yAxis);
        sectorChart.setAnimated(false);
        sectorChart.setLegendVisible(false);

        leftChartCard.getChildren().addAll(leftTitle, sectorChart);

        VBox rightChartCard = new VBox(10);
        rightChartCard.getStyleClass().add("panel-card");
        rightChartCard.setPadding(new Insets(15));

        Label rightTitle = new Label("ТИПИ ПОШКОДЖЕНЬ");
        rightTitle.getStyleClass().add("section-title");

        defectChart = new PieChart();
        defectChart.setLabelsVisible(true);
        defectChart.setAnimated(false);

        rightChartCard.getChildren().addAll(rightTitle, defectChart);

        view.add(statsPane, 0, 0, 2, 1);
        view.add(leftChartCard, 0, 1);
        view.add(rightChartCard, 1, 1);

        refresh();
    }

    private Label createStatCard(String title, String value) {
        Label label = new Label(title + System.lineSeparator() + value);
        label.getStyleClass().add("stat-card");
        label.setAlignment(Pos.CENTER);
        label.setTextAlignment(TextAlignment.CENTER);
        label.setWrapText(true);
        return label;
    }

    public void refresh() {
        totalLabel.setText("ЗАГАЛЬНО ЗАВДАНЬ\n" + taskManager.getTotalTasks());
        activeLabel.setText("АКТИВНІ\n" + taskManager.getActiveTasks());
        completedLabel.setText("ЗАВЕРШЕНІ\n" + taskManager.getCompletedTasks());
        criticalLabel.setText("КРИТИЧНІ\n" + taskManager.getCriticalTasks());
        budgetLabel.setText("ПОТРІБНИЙ БЮДЖЕТ\n$" + String.format("%,.0f", taskManager.getTotalBudget()));
        avgAreaLabel.setText("СЕРЕДНЯ ПЛОЩА\n" + String.format("%.1f м²", taskManager.getAverageArea()));
        avgProgressLabel.setText("СЕРЕДНІЙ ПРОГРЕС\n" + String.format("%.0f%%", taskManager.getAverageProgress() * 100));
        missingBudgetLabel.setText("ДЕФІЦИТ БЮДЖЕТУ\n$" + String.format("%,.0f", taskManager.getTotalMissingBudget()));

        RepairTask topTask = taskManager.getMostCriticalTask();
        topPriorityLabel.setText("ПРІОРИТЕТ №1\n" + (topTask == null ? "—" : topTask.getSector() + " / #" + topTask.getId()));

        sectorChart.getData().clear();
        XYChart.Series<String, Number> sectorSeries = new XYChart.Series<>();
        Map<String, Long> sectorMap = taskManager.getTasksBySector();
        for (String sector : Arrays.asList("A1", "A2", "B1", "B2")) {
            sectorSeries.getData().add(new XYChart.Data<>(sector, sectorMap.getOrDefault(sector, 0L)));
        }
        sectorChart.getData().add(sectorSeries);

        defectChart.getData().clear();
        Map<String, Long> defectMap = taskManager.getTasksByDefectType();
        defectMap.forEach((key, value) -> defectChart.getData().add(new PieChart.Data(key + " [" + value + "]", value)));
    }

    public Node getView() {
        return view;
    }
}
package application;

import javafx.geometry.Insets;
import javafx.scene.Node;
import javafx.scene.control.Button;
import javafx.scene.control.Label;
import javafx.scene.control.TextArea;
import javafx.scene.layout.HBox;
import javafx.scene.layout.VBox;

import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;
import java.util.Comparator;

public class ReportsController {
    private final TaskManager taskManager;
    private final LogController logController;

    private VBox view;
    private TextArea reportArea;

    public ReportsController(TaskManager taskManager, LogController logController) {
        this.taskManager = taskManager;
        this.logController = logController;
        initializeUI();
    }

    private void initializeUI() {
        view = new VBox(15);
        view.getStyleClass().add("content-pane");
        view.setPadding(new Insets(20));

        Label title = new Label("АНАЛІТИЧНІ ЗВІТИ");
        title.getStyleClass().add("page-title");

        HBox controls = new HBox(10);

        Button fullReportBtn = new Button("ПОВНИЙ ЗВІТ");
        fullReportBtn.getStyleClass().add("accent-button");
        fullReportBtn.setOnAction(e -> generateFullReport());

        Button criticalReportBtn = new Button("КРИТИЧНІ ЗАДАЧІ");
        criticalReportBtn.getStyleClass().add("secondary-button");
        criticalReportBtn.setOnAction(e -> generateCriticalReport());

        Button sectorReportBtn = new Button("СТАТИСТИКА ПО СЕКТОРАХ");
        sectorReportBtn.getStyleClass().add("secondary-button");
        sectorReportBtn.setOnAction(e -> generateSectorReport());

        controls.getChildren().addAll(fullReportBtn, criticalReportBtn, sectorReportBtn);

        reportArea = new TextArea();
        reportArea.setEditable(false);
        reportArea.getStyleClass().add("console");
        reportArea.setPrefHeight(560);

        view.getChildren().addAll(title, controls, reportArea);

        generateFullReport();
    }

    private void generateFullReport() {
        StringBuilder sb = new StringBuilder();
        sb.append(buildHeader("ПОВНИЙ ОПЕРАТИВНИЙ ЗВІТ"));
        sb.append("Загальна кількість задач: ").append(taskManager.getTotalTasks()).append(System.lineSeparator());
        sb.append("Активні задачі: ").append(taskManager.getActiveTasks()).append(System.lineSeparator());
        sb.append("Завершені задачі: ").append(taskManager.getCompletedTasks()).append(System.lineSeparator());
        sb.append("Критичні задачі: ").append(taskManager.getCriticalTasks()).append(System.lineSeparator());
        sb.append("Потрібний бюджет: $").append(String.format("%,.0f", taskManager.getTotalBudget())).append(System.lineSeparator());
        sb.append("Виділений бюджет: $").append(String.format("%,.0f", taskManager.getTotalAllocatedBudget())).append(System.lineSeparator());
        sb.append("Дефіцит: $").append(String.format("%,.0f", taskManager.getTotalMissingBudget())).append(System.lineSeparator());
        sb.append(System.lineSeparator());
        sb.append("СПИСОК ЗАВДАНЬ").append(System.lineSeparator());
        sb.append("----------------------------------------------------------------").append(System.lineSeparator());

        taskManager.getAllTasks().stream()
                .sorted(Comparator.comparing(RepairTask::getDeadline))
                .forEach(task -> sb.append(task).append(System.lineSeparator()));

        reportArea.setText(sb.toString());
        logController.log("Сформовано повний звіт");
    }

    private void generateCriticalReport() {
        StringBuilder sb = new StringBuilder();
        sb.append(buildHeader("ЗВІТ ПО КРИТИЧНИХ ЗАВДАННЯХ"));

        var criticalTasks = taskManager.getCriticalTaskList();
        if (criticalTasks.isEmpty()) {
            sb.append("Критичних задач не виявлено.").append(System.lineSeparator());
        } else {
            for (RepairTask task : criticalTasks) {
                sb.append("#").append(task.getId())
                        .append(" | ")
                        .append(task.getSector())
                        .append(" | ")
                        .append(task.getDefectType())
                        .append(" | needed $").append(String.format("%,.0f", task.getEstimatedBudget()))
                        .append(" | missing $").append(String.format("%,.0f", task.getMissingBudget()))
                        .append(" | deadline ").append(task.getDeadline())
                        .append(System.lineSeparator());
            }
        }

        reportArea.setText(sb.toString());
        logController.log("Сформовано звіт по критичних задачах");
    }

    private void generateSectorReport() {
        StringBuilder sb = new StringBuilder();
        sb.append(buildHeader("СТАТИСТИКА ПО СЕКТОРАХ"));

        taskManager.getTasksBySector().forEach((sector, count) -> {
            sb.append("Сектор ").append(sector)
                    .append(": ")
                    .append(count)
                    .append(" задач")
                    .append(System.lineSeparator());

            taskManager.getTasksForSector(sector).forEach(task ->
                    sb.append("   - #")
                            .append(task.getId())
                            .append(" / ")
                            .append(task.getDefectType())
                            .append(" / ")
                            .append(task.getPriorityLevel())
                            .append(" / missing $")
                            .append(String.format("%,.0f", task.getMissingBudget()))
                            .append(System.lineSeparator())
            );

            sb.append(System.lineSeparator());
        });

        if (taskManager.getTasksBySector().isEmpty()) {
            sb.append("Дані по секторах відсутні.").append(System.lineSeparator());
        }

        reportArea.setText(sb.toString());
        logController.log("Сформовано секторний звіт");
    }

    private String buildHeader(String title) {
        return title + System.lineSeparator()
                + "Дата формування: " + LocalDateTime.now().format(DateTimeFormatter.ofPattern("dd.MM.yyyy HH:mm:ss"))
                + System.lineSeparator()
                + "============================================================"
                + System.lineSeparator()
                + System.lineSeparator();
    }

    public Node getView() {
        return view;
    }
}
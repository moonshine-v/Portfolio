package application;

import javafx.geometry.Insets;
import javafx.scene.Node;
import javafx.scene.canvas.Canvas;
import javafx.scene.canvas.GraphicsContext;
import javafx.scene.control.Label;
import javafx.scene.control.TextArea;
import javafx.scene.layout.BorderPane;
import javafx.scene.layout.VBox;
import javafx.scene.paint.Color;
import javafx.scene.text.Font;

import java.util.List;

public class MapController {
    private final TaskManager taskManager;
    private final LogController logController;

    private BorderPane view;
    private Canvas canvas;
    private TextArea infoArea;

    public MapController(TaskManager taskManager, LogController logController) {
        this.taskManager = taskManager;
        this.logController = logController;
        initializeUI();
    }

    private void initializeUI() {
        view = new BorderPane();
        view.getStyleClass().add("content-pane");
        view.setPadding(new Insets(20));

        Label title = new Label("ОПЕРАТИВНА КАРТА АЕРОДРОМУ");
        title.getStyleClass().add("page-title");

        canvas = new Canvas(900, 460);
        drawMap(canvas.getGraphicsContext2D());

        canvas.setOnMouseClicked(event -> {
            String sector = detectSector(event.getX(), event.getY());
            if (sector != null) {
                showSectorInfo(sector);
                logController.log("Вибрано сектор на карті: " + sector);
            }
        });

        infoArea = new TextArea();
        infoArea.setEditable(false);
        infoArea.setWrapText(true);
        infoArea.setPrefRowCount(10);
        infoArea.getStyleClass().add("console");
        infoArea.setText("Оберіть сектор на карті для отримання оперативної інформації.");

        VBox topBox = new VBox(10, title);
        topBox.setPadding(new Insets(0, 0, 15, 0));

        view.setTop(topBox);
        view.setCenter(canvas);
        view.setBottom(infoArea);
        BorderPane.setMargin(infoArea, new Insets(15, 0, 0, 0));
    }

    private void drawMap(GraphicsContext gc) {
        gc.setFill(Color.web("#0f1a2f"));
        gc.fillRoundRect(0, 0, 900, 460, 18, 18);

        gc.setStroke(Color.web("#00d2ff"));
        gc.setLineWidth(2.5);
        gc.setFont(Font.font("Consolas", 18));
        gc.strokeText("AIRFIELD RUNWAY CONTROL SCHEME", 275, 30);

        gc.setStroke(Color.web("#4dd8ff"));
        gc.strokeRoundRect(80, 80, 740, 280, 20, 20);

        gc.setFill(Color.web("#1b263b"));
        gc.fillRect(120, 120, 150, 200);
        gc.fillRect(300, 120, 150, 200);
        gc.fillRect(480, 120, 150, 200);
        gc.fillRect(660, 120, 120, 200);

        gc.setStroke(Color.web("#00f5ff"));
        gc.strokeRect(120, 120, 150, 200);
        gc.strokeRect(300, 120, 150, 200);
        gc.strokeRect(480, 120, 150, 200);
        gc.strokeRect(660, 120, 120, 200);

        gc.setFont(Font.font("Consolas", 26));
        gc.strokeText("A1", 175, 225);
        gc.strokeText("A2", 355, 225);
        gc.strokeText("B1", 535, 225);
        gc.strokeText("B2", 700, 225);
    }

    private String detectSector(double x, double y) {
        if (x >= 120 && x <= 270 && y >= 120 && y <= 320) return "A1";
        if (x >= 300 && x <= 450 && y >= 120 && y <= 320) return "A2";
        if (x >= 480 && x <= 630 && y >= 120 && y <= 320) return "B1";
        if (x >= 660 && x <= 780 && y >= 120 && y <= 320) return "B2";
        return null;
    }

    private void showSectorInfo(String sector) {
        List<RepairTask> tasks = taskManager.getTasksForSector(sector);

        StringBuilder builder = new StringBuilder();
        builder.append("SECTOR ").append(sector).append(System.lineSeparator());
        builder.append("--------------------------------").append(System.lineSeparator());
        builder.append("Активних записів: ").append(tasks.size()).append(System.lineSeparator());

        if (tasks.isEmpty()) {
            builder.append("У секторі відсутні ремонтні задачі.").append(System.lineSeparator());
        } else {
            for (RepairTask task : tasks) {
                builder.append("#").append(task.getId())
                        .append(" | ")
                        .append(task.getDefectType())
                        .append(" | ")
                        .append(String.format("%.0f%%", task.getCompletionPercentage() * 100))
                        .append(" | ")
                        .append(task.getPriorityLevel())
                        .append(" | need $")
                        .append(String.format("%,.0f", task.getMissingBudget()))
                        .append(System.lineSeparator());
            }
        }

        infoArea.setText(builder.toString());
    }

    public Node getView() {
        return view;
    }
}
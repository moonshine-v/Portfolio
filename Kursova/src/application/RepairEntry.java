package application;

import javafx.beans.property.*;

public class RepairEntry {
    private final StringProperty objectName;
    private final StringProperty defectDescription;
    private final DoubleProperty area;
    private final DoubleProperty cost;
    private final IntegerProperty daysCount;

    public RepairEntry(String name, String def, double a, double c, int d) {
        this.objectName = new SimpleStringProperty(name);
        this.defectDescription = new SimpleStringProperty(def);
        this.area = new SimpleDoubleProperty(a);
        this.cost = new SimpleDoubleProperty(c);
        this.daysCount = new SimpleIntegerProperty(d);
    }

    // Ці методи (геттери властивостей) ОБОВ'ЯЗКОВІ для TableView
    public StringProperty objectNameProperty() { return objectName; }
    public StringProperty defectDescriptionProperty() { return defectDescription; }
    public DoubleProperty areaProperty() { return area; }
    public DoubleProperty costProperty() { return cost; }
    public IntegerProperty daysCountProperty() { return daysCount; }

    // Звичайні геттери для логіки
    public String getObjectName() { return objectName.get(); }
    public double getArea() { return area.get(); }
    public double getCost() { return cost.get(); }

    public String toDataString() {
        return getObjectName() + "|" + defectDescription.get() + "|" + area.get() + "|" + cost.get() + "|" + daysCount.get();
    }

    public static RepairEntry parse(String s) {
        String[] p = s.split("\\|");
        return new RepairEntry(p[0], p[1], Double.parseDouble(p[2]), Double.parseDouble(p[3]), Integer.parseInt(p[4]));
    }
}